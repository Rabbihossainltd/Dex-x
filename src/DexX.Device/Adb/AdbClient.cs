using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Validation;
using DexX.Device.Discovery;

namespace DexX.Device.Adb;

public sealed class AdbClient : IAdbClient
{
    private readonly IProcessRunner _processRunner;
    private readonly Func<string?> _customAdbPathProvider;
    private readonly ILoggerService? _logger;

    public string? ResolvedAdbPath { get; private set; }

    public AdbClient(
        IProcessRunner processRunner,
        Func<string?> customAdbPathProvider,
        ILoggerService? logger = null)
    {
        _processRunner = processRunner;
        _customAdbPathProvider = customAdbPathProvider;
        _logger = logger;
    }

    public async Task<AdbAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        var path = ToolLocator.FindAdb(_customAdbPathProvider());
        ResolvedAdbPath = path;

        if (string.IsNullOrEmpty(path))
        {
            return new AdbAvailabilityResult(
                false,
                null,
                null,
                DexXErrorCode.AdbMissing,
                ErrorCatalog.Get(DexXErrorCode.AdbMissing).Explanation);
        }

        try
        {
            var result = await _processRunner.RunAsync(path, new[] { "version" }, TimeSpan.FromSeconds(8), cancellationToken)
                .ConfigureAwait(false);

            if (result.TimedOut || !result.IsSuccess)
            {
                return new AdbAvailabilityResult(
                    false,
                    path,
                    null,
                    DexXErrorCode.AdbUnresponsive,
                    $"ADB found at '{path}', but 'adb version' failed: {result.StandardError}");
            }

            var version = AdbOutputParser.ParseAdbVersion(result.StandardOutput);
            return new AdbAvailabilityResult(true, path, version, null, $"ADB {version ?? "ready"} available.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            _logger?.Log(LogSeverity.Error, "ADB", "Failed to invoke adb executable.", path, ex);
            return new AdbAvailabilityResult(
                false,
                path,
                null,
                DexXErrorCode.AdbMissing,
                $"Could not execute '{path}': {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<AndroidDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var result = await _processRunner.RunAsync(adb, new[] { "devices", "-l" }, TimeSpan.FromSeconds(10), cancellationToken)
            .ConfigureAwait(false);

        if (result.TimedOut)
        {
            throw new DexXException(DexXErrorCode.AdbUnresponsive, "Timed out while running 'adb devices -l'.");
        }

        if (!result.IsSuccess)
        {
            var code = AdbOutputParser.ClassifyAdbError(result.StandardError, result.StandardOutput);
            throw new DexXException(code, $"Failed to list devices: {result.StandardError}");
        }

        var devices = AdbOutputParser.ParseDevicesLong(result.StandardOutput);
        if (result.StandardError.Contains("doesn't match this client", StringComparison.OrdinalIgnoreCase))
        {
            _logger?.Log(LogSeverity.Warning, "ADB", "ADB version mismatch detected between client and running server.", result.StandardError);
        }

        return devices;
    }

    public async Task<AndroidDeviceInfo> PopulateDeviceDetailsAsync(AndroidDeviceInfo device, CancellationToken cancellationToken = default)
    {
        if (device.State != AdbDeviceState.Device)
        {
            return device;
        }

        var adb = EnsureAdbPath();
        var serial = EnsureValidSerial(device.Serial);

        var manufacturerTask = GetPropAsync(adb, serial, "ro.product.manufacturer", cancellationToken);
        var modelTask = GetPropAsync(adb, serial, "ro.product.model", cancellationToken);
        var androidVerTask = GetPropAsync(adb, serial, "ro.build.version.release", cancellationToken);
        var apiLevelTask = GetPropAsync(adb, serial, "ro.build.version.sdk", cancellationToken);
        var wmSizeTask = _processRunner.RunAsync(adb, new[] { "-s", serial, "shell", "wm", "size" }, TimeSpan.FromSeconds(6), cancellationToken);
        var batteryTask = _processRunner.RunAsync(adb, new[] { "-s", serial, "shell", "dumpsys", "battery" }, TimeSpan.FromSeconds(6), cancellationToken);

        await Task.WhenAll(manufacturerTask, modelTask, androidVerTask, apiLevelTask, wmSizeTask, batteryTask).ConfigureAwait(false);

        var apiRaw = await apiLevelTask.ConfigureAwait(false);
        int? apiLevel = int.TryParse(apiRaw, out var parsedApi) ? parsedApi : null;
        var wmSize = (await wmSizeTask.ConfigureAwait(false)).IsSuccess
            ? AdbOutputParser.ParseWmSize((await wmSizeTask.ConfigureAwait(false)).StandardOutput)
            : null;
        var battery = (await batteryTask.ConfigureAwait(false)).IsSuccess
            ? AdbOutputParser.ParseBatteryLevel((await batteryTask.ConfigureAwait(false)).StandardOutput)
            : null;

        var audioSupported = apiLevel is >= 30;
        var audioNote = apiLevel switch
        {
            null => "Could not detect Android API level; audio support will be confirmed when streaming starts.",
            >= 30 => "Android 11+ detected. System audio capture is supported on most devices (some OEMs/apps restrict playback capture).",
            _ => $"Android API {apiLevel} detected. scrcpy device audio capture requires Android 11 (API 30) or higher."
        };

        return device with
        {
            Manufacturer = await manufacturerTask.ConfigureAwait(false) ?? device.Manufacturer,
            Model = await modelTask.ConfigureAwait(false) ?? device.Model,
            AndroidVersion = await androidVerTask.ConfigureAwait(false),
            ApiLevel = apiLevel,
            ScreenWidth = wmSize?.Width,
            ScreenHeight = wmSize?.Height,
            BatteryPercent = battery,
            Capabilities = new DeviceCapabilities
            {
                AudioCaptureSupported = audioSupported,
                AudioSupportNote = audioNote,
                ScreenOffSupported = true,
                RotationControlSupported = true,
                ClipboardSyncSupported = true,
                AppLaunchSupported = true,
                RelativeMouseSupported = false,
                RelativeMouseNote = "Touch-pan look emulation is best-effort via injected touch drag; compatibility varies by game."
            }
        };
    }

    public async Task<IReadOnlyList<InstalledAppInfo>> ListInstalledAppsAsync(string serial, CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "shell", "pm", "list", "packages", "-3" },
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw new DexXException(AdbOutputParser.ClassifyAdbError(result.StandardError, result.StandardOutput), result.StandardError);
        }

        return AdbOutputParser.ParsePackageList(result.StandardOutput);
    }

    public async Task RestartServerAsync(CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        _logger?.Log(LogSeverity.Warning, "ADB", "User explicitly requested ADB server restart (kill-server / start-server).");
        await _processRunner.RunAsync(adb, new[] { "kill-server" }, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        var start = await _processRunner.RunAsync(adb, new[] { "start-server" }, TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        if (!start.IsSuccess)
        {
            throw new DexXException(DexXErrorCode.AdbUnresponsive, $"Failed to start ADB server: {start.StandardError}");
        }
    }

    public async Task<int> ForwardPortAsync(string serial, int localPort, string remoteAbstractSocket, CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        if (localPort <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(localPort), "Local port must be positive.");
        }

        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "forward", $"tcp:{localPort}", $"localabstract:{remoteAbstractSocket}" },
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw new DexXException(DexXErrorCode.StreamStartupFailed, $"adb forward failed: {result.StandardError}");
        }

        return localPort;
    }

    public async Task RemoveForwardAsync(string serial, int localPort, CancellationToken cancellationToken = default)
    {
        var adb = ToolLocator.FindAdb(_customAdbPathProvider()) ?? ResolvedAdbPath;
        if (string.IsNullOrEmpty(adb) || !PathAndPackageValidator.IsValidSerial(serial) || localPort <= 0)
        {
            return;
        }

        try
        {
            await _processRunner.RunAsync(
                adb,
                new[] { "-s", serial, "forward", "--remove", $"tcp:{localPort}" },
                TimeSpan.FromSeconds(5),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Debug, "ADB", $"Cleanup forward --remove tcp:{localPort} failed.", exception: ex);
        }
    }

    public async Task PushAsync(string serial, string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        if (!File.Exists(localPath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Local file not found: {localPath}");
        }

        if (!PathAndPackageValidator.IsValidAndroidPath(remotePath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Invalid remote Android path: {remotePath}");
        }

        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "push", localPath, remotePath },
            TimeSpan.FromMinutes(2),
            cancellationToken).ConfigureAwait(false);

        if (result.Cancelled)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (!result.IsSuccess)
        {
            throw new DexXException(AdbOutputParser.ClassifyAdbError(result.StandardError, result.StandardOutput), result.StandardError);
        }
    }

    public async Task<byte[]> CaptureScreenshotPngAsync(string serial, CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        var bytes = await _processRunner.RunForBytesAsync(
            adb,
            new[] { "-s", safeSerial, "exec-out", "screencap", "-p" },
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            throw new DexXException(DexXErrorCode.ActionFailed, "Device did not return a valid PNG screenshot.");
        }

        return bytes;
    }

    public async Task SendKeyEventAsync(string serial, int androidKeyCode, CancellationToken cancellationToken = default)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "shell", "input", "keyevent", androidKeyCode.ToString() },
            TimeSpan.FromSeconds(6),
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw new DexXException(AdbOutputParser.ClassifyAdbError(result.StandardError, result.StandardOutput), result.StandardError);
        }
    }

    public async Task LaunchAppAsync(string serial, string packageName, CancellationToken cancellationToken = default)
    {
        if (!PathAndPackageValidator.IsValidPackageName(packageName))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Invalid Android package name: '{packageName}'.");
        }

        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "shell", "monkey", "-p", packageName.Trim(), "-c", "android.intent.category.LAUNCHER", "1" },
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw new DexXException(DexXErrorCode.ActionFailed, $"Failed to launch '{packageName}': {result.StandardError} {result.StandardOutput}".Trim());
        }
    }

    public async Task<bool> RemotePathExistsAsync(string serial, string remotePath, CancellationToken cancellationToken = default)
    {
        if (!PathAndPackageValidator.IsValidAndroidPath(remotePath))
        {
            return false;
        }

        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        // Use test -e with quoted single path safely via adb shell args (no arbitrary shell injection).
        var escaped = remotePath.Replace("'", "'\\''");
        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "shell", $"test -e '{escaped}' && echo EXISTS || echo MISSING" },
            TimeSpan.FromSeconds(6),
            cancellationToken).ConfigureAwait(false);

        return result.IsSuccess && result.StandardOutput.Contains("EXISTS", StringComparison.Ordinal);
    }

    public async Task RemoveRemoteFileAsync(string serial, string remotePath, CancellationToken cancellationToken = default)
    {
        if (!PathAndPackageValidator.IsValidAndroidPath(remotePath))
        {
            return;
        }

        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);
        var escaped = remotePath.Replace("'", "'\\''");
        await _processRunner.RunAsync(
            adb,
            new[] { "-s", safeSerial, "shell", $"rm -f '{escaped}'" },
            TimeSpan.FromSeconds(6),
            cancellationToken).ConfigureAwait(false);
    }

    public IProcessHandle StartScrcpyServerProcess(string serial, string remoteJarPath, IReadOnlyList<string> serverArguments)
    {
        var adb = EnsureAdbPath();
        var safeSerial = EnsureValidSerial(serial);

        if (!PathAndPackageValidator.IsSafeAndroidToken(remoteJarPath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Unsafe remote jar path: '{remoteJarPath}'.");
        }

        foreach (var token in serverArguments)
        {
            if (!PathAndPackageValidator.IsSafeAndroidToken(token))
            {
                throw new DexXException(DexXErrorCode.ScrcpyServerFailedToStart, $"Rejected unsafe scrcpy server argument: '{token}'.");
            }
        }

        // adb shell joins arguments on device side; every token has been strictly validated.
        var shellCmd = new List<string>
        {
            "-s", safeSerial, "shell",
            $"CLASSPATH={remoteJarPath}",
            "app_process", "/", "com.genymobile.scrcpy.Server"
        };
        shellCmd.AddRange(serverArguments);

        return _processRunner.StartLongRunning(adb, shellCmd, redirectStandardInput: false, redirectStandardOutput: true, redirectStandardError: true);
    }

    private string EnsureAdbPath()
    {
        var path = ToolLocator.FindAdb(_customAdbPathProvider()) ?? ResolvedAdbPath;
        if (string.IsNullOrEmpty(path))
        {
            throw new DexXException(DexXErrorCode.AdbMissing);
        }

        ResolvedAdbPath = path;
        return path;
    }

    private static string EnsureValidSerial(string serial)
    {
        if (!PathAndPackageValidator.IsValidSerial(serial))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Invalid ADB device serial: '{AndroidDeviceInfo.MaskSerial(serial)}'.");
        }

        return serial;
    }

    private async Task<string?> GetPropAsync(string adb, string serial, string propName, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            adb,
            new[] { "-s", serial, "shell", "getprop", propName },
            TimeSpan.FromSeconds(5),
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return null;
        }

        var val = result.StandardOutput.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }
}
