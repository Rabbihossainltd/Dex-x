using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Device.Adb;
using DexX.Device.Processes;
using DexX.Device.Sessions;
using Xunit;

namespace DexX.Device.Tests;

public sealed class AdbOutputParserTests
{
    [Fact]
    public void ParseAdbVersion_ExtractsSemanticVersion()
    {
        var output = "Android Debug Bridge version 1.0.41\nVersion 35.0.2-12147458\nInstalled as C:\\platform-tools\\adb.exe";
        Assert.Equal("1.0.41", AdbOutputParser.ParseAdbVersion(output));
    }

    [Fact]
    public void ParseDevicesLong_ParsesMultipleStatesAccurately()
    {
        var output = """
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            R58N123456X            device usb:1-2 product:y2sx model:SM_G985F device:y2s transport_id:1
            emulator-5554          offline transport_id:2
            1234567890ABCDEF       unauthorized usb:1-3 transport_id:3
            """;

        var devices = AdbOutputParser.ParseDevicesLong(output);
        Assert.Equal(3, devices.Count);

        Assert.Equal("R58N123456X", devices[0].Serial);
        Assert.Equal(AdbDeviceState.Device, devices[0].State);
        Assert.Equal("SM G985F", devices[0].Model);
        Assert.Equal("1", devices[0].TransportId);

        Assert.Equal(AdbDeviceState.Offline, devices[1].State);
        Assert.Equal(AdbDeviceState.Unauthorized, devices[2].State);
    }

    [Fact]
    public void ParseWmSize_PrefersOverrideOverPhysical()
    {
        var output = "Physical size: 1080x2400\nOverride size: 720x1600";
        Assert.Equal((720, 1600), AdbOutputParser.ParseWmSize(output));
    }

    [Fact]
    public void ParseBatteryLevel_ReturnsValidPercentage()
    {
        var output = "Current Battery Service state:\n  AC powered: false\n  USB powered: true\n  level: 78\n  temperature: 310";
        Assert.Equal(78, AdbOutputParser.ParseBatteryLevel(output));
    }

    [Fact]
    public void ParsePackageList_ExtractsSortedPackages()
    {
        var output = "package:com.zeta.game\npackage:com.alpha.app\n";
        var apps = AdbOutputParser.ParsePackageList(output);
        Assert.Equal(2, apps.Count);
        Assert.Equal("com.alpha.app", apps[0].PackageName);
        Assert.Equal("com.zeta.game", apps[1].PackageName);
    }

    [Theory]
    [InlineData("error: device unauthorized.", DexXErrorCode.DeviceUnauthorized)]
    [InlineData("error: device offline", DexXErrorCode.DeviceOffline)]
    [InlineData("adb: error: no devices/emulators found", DexXErrorCode.NoDeviceConnected)]
    [InlineData("No space left on device", DexXErrorCode.InsufficientPhoneStorage)]
    [InlineData("Permission denied", DexXErrorCode.FilePermissionDenied)]
    [InlineData("adb server version (40) doesn't match this client (41)", DexXErrorCode.AdbVersionConflict)]
    public void ClassifyAdbError_MapsKnownFailures(string stderr, DexXErrorCode expected)
    {
        Assert.Equal(expected, AdbOutputParser.ClassifyAdbError(stderr, string.Empty));
    }
}

public sealed class SafeProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_HandlesArgumentsWithSpacesAndNonAscii()
    {
        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        var arg = "hello world বাংলা";
        var res = await runner.RunAsync("/bin/echo", new[] { arg }, TimeSpan.FromSeconds(5));

        Assert.True(res.IsSuccess);
        Assert.Equal(arg, res.StandardOutput);
    }

    [Fact]
    public async Task RunAsync_TimesOutLongCommandCleanly()
    {
        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        var res = await runner.RunAsync("/bin/sleep", new[] { "10" }, TimeSpan.FromMilliseconds(200));

        Assert.True(res.TimedOut);
        Assert.False(res.IsSuccess);
    }
}

public sealed class SessionManagerTests
{
    private sealed class FakeAdbClient : IAdbClient
    {
        public AdbAvailabilityResult Availability { get; set; } = new(true, "/usr/bin/adb", "1.0.41", null, "ok");
        public List<AndroidDeviceInfo> Devices { get; set; } = new();
        public string? ResolvedAdbPath => Availability.ExecutablePath;

        public Task<AdbAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default) => Task.FromResult(Availability);
        public Task<IReadOnlyList<AndroidDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AndroidDeviceInfo>>(Devices.ToList());
        public Task<AndroidDeviceInfo> PopulateDeviceDetailsAsync(AndroidDeviceInfo device, CancellationToken cancellationToken = default) =>
            Task.FromResult(device with { Manufacturer = "TestOEM", AndroidVersion = "14", ApiLevel = 34, ScreenWidth = 1080, ScreenHeight = 2400 });
        public Task<IReadOnlyList<InstalledAppInfo>> ListInstalledAppsAsync(string serial, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<InstalledAppInfo>>(Array.Empty<InstalledAppInfo>());
        public Task RestartServerAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> ForwardPortAsync(string serial, int localPort, string remoteAbstractSocket, CancellationToken cancellationToken = default) => Task.FromResult(localPort);
        public Task RemoveForwardAsync(string serial, int localPort, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PushAsync(string serial, string localPath, string remotePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<byte[]> CaptureScreenshotPngAsync(string serial, CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<byte>());
        public Task SendKeyEventAsync(string serial, int androidKeyCode, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchAppAsync(string serial, string packageName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RemotePathExistsAsync(string serial, string remotePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task RemoveRemoteFileAsync(string serial, string remotePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IProcessHandle StartScrcpyServerProcess(string serial, string remoteJarPath, IReadOnlyList<string> serverArguments) => throw new NotSupportedException();
    }

    [Fact]
    public async Task RefreshDevices_TransitionsThroughAllCoreStates()
    {
        var fake = new FakeAdbClient
        {
            Availability = new(false, null, null, DexXErrorCode.AdbMissing, "missing")
        };
        using var sm = new SessionManager(fake);

        await sm.RefreshDevicesAsync();
        Assert.Equal(ConnectionState.AdbUnavailable, sm.StateMachine.Current);

        fake.Availability = new(true, "/usr/bin/adb", "1.0.41", null, "ok");
        await sm.RefreshDevicesAsync();
        Assert.Equal(ConnectionState.NoDevice, sm.StateMachine.Current);

        fake.Devices = new() { new AndroidDeviceInfo { Serial = "SER1", State = AdbDeviceState.Unauthorized } };
        await sm.RefreshDevicesAsync();
        Assert.Equal(ConnectionState.DeviceUnauthorized, sm.StateMachine.Current);

        fake.Devices = new() { new AndroidDeviceInfo { Serial = "SER1", State = AdbDeviceState.Device, Model = "Pixel" } };
        await sm.RefreshDevicesAsync();
        Assert.Equal(ConnectionState.DeviceReady, sm.StateMachine.Current);

        await sm.BeginConnectingAsync("SER1");
        Assert.Equal(ConnectionState.Connecting, sm.StateMachine.Current);

        await sm.MarkStreamingAsync();
        Assert.Equal(ConnectionState.Streaming, sm.StateMachine.Current);

        // Simulate cable unplug during streaming
        fake.Devices.Clear();
        await sm.RefreshDevicesAsync();
        Assert.Equal(ConnectionState.NoDevice, sm.StateMachine.Current);
    }
}
