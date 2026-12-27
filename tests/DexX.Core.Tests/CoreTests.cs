using DexX.Core.Models;
using DexX.Core.Services;
using DexX.Core.State;
using DexX.Core.Validation;
using Xunit;

namespace DexX.Core.Tests;

public sealed class StateMachineTests
{
    [Fact]
    public void ValidLifecycleTransitions_SucceedAndRaiseEvents()
    {
        var sm = new SessionStateMachine(ConnectionState.AdbUnavailable);
        var seen = new List<ConnectionState>();
        sm.StateChanged += (_, e) => seen.Add(e.Current);

        sm.Transition(ConnectionState.NoDevice, "adb ready");
        sm.Transition(ConnectionState.DeviceUnauthorized, "plugged in");
        sm.Transition(ConnectionState.DeviceReady, "rsa approved");
        sm.Transition(ConnectionState.Connecting, "start stream");
        sm.Transition(ConnectionState.Streaming, "video active");
        sm.Transition(ConnectionState.Disconnecting, "user stop");
        sm.Transition(ConnectionState.DeviceReady, "stopped");

        Assert.Equal(ConnectionState.DeviceReady, sm.Current);
        Assert.Equal(7, seen.Count);
    }

    [Fact]
    public void InvalidTransition_NoDeviceToStreaming_IsRejected()
    {
        var sm = new SessionStateMachine(ConnectionState.NoDevice);
        Assert.False(sm.TryTransition(ConnectionState.Streaming));
        Assert.Throws<InvalidOperationException>(() => sm.Transition(ConnectionState.Streaming));
        Assert.Equal(ConnectionState.NoDevice, sm.Current);
    }

    [Fact]
    public void ForceReset_OverridesAnyState()
    {
        var sm = new SessionStateMachine(ConnectionState.Streaming);
        sm.ForceReset(ConnectionState.NoDevice, "shutdown");
        Assert.Equal(ConnectionState.NoDevice, sm.Current);
    }
}

public sealed class SettingsAndValidationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"dexx-core-tests-{Guid.NewGuid():N}");

    public SettingsAndValidationTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CorruptSettingsFile_RecoversWithBackupAndDefaults()
    {
        var store = new JsonSettingsStore(_tempDir);
        File.WriteAllText(store.SettingsFilePath, "{ not valid json !!!");

        var loaded = store.Load(out var notice);

        Assert.NotNull(notice);
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("Light", loaded.Ui.Theme);
        Assert.Single(Directory.GetFiles(_tempDir, "settings.json.corrupt.*.bak"));
    }

    [Fact]
    public void SettingsValidator_ClampsUnsafeValues_AndEnforcesClipboardOff()
    {
        var raw = new AppSettings
        {
            SchemaVersion = 99,
            Streaming = new StreamingSettings { MaxSize = 1029, VideoBitRateBps = 999_999_999, MaxFps = 999 },
            Audio = new AudioSettings { Volume = 5.0 },
            Clipboard = new ClipboardSettings { Enabled = false, SyncDirection = ClipboardSyncDirection.Bidirectional },
            Ui = new UiSettings { Theme = "NeonRainbow" }
        };

        var normalized = SettingsValidator.ValidateAndNormalize(raw, out var warnings);

        Assert.NotEmpty(warnings);
        Assert.Equal("Light", normalized.Ui.Theme);
        Assert.Equal(1024, normalized.Streaming.MaxSize);
        Assert.Equal(50_000_000, normalized.Streaming.VideoBitRateBps);
        Assert.Equal(120, normalized.Streaming.MaxFps);
        Assert.Equal(1.0, normalized.Audio.Volume);
        Assert.Equal(ClipboardSyncDirection.Disabled, normalized.Clipboard.SyncDirection);
    }

    [Fact]
    public void ExportSettings_StripsDeviceSerial()
    {
        var store = new JsonSettingsStore(_tempDir);
        var s = AppSettings.CreateDefaults();
        s.Ui.LastSelectedDeviceSerial = "R58N123456X";
        s.Streaming.MaxSize = 720;

        var exportPath = Path.Combine(_tempDir, "exported.json");
        store.Export(s, exportPath);

        var json = File.ReadAllText(exportPath);
        Assert.DoesNotContain("R58N123456X", json);

        var imported = store.Import(exportPath);
        Assert.Null(imported.Ui.LastSelectedDeviceSerial);
        Assert.Equal(720, imported.Streaming.MaxSize);
    }

    [Theory]
    [InlineData("com.example.game", true)]
    [InlineData("org.lineageos.jelly_2", true)]
    [InlineData("singleword", false)]
    [InlineData("com.bad;rm -rf /", false)]
    [InlineData("", false)]
    public void PackageNameValidator_AcceptsValidAndRejectsInjection(string pkg, bool expected)
    {
        Assert.Equal(expected, PathAndPackageValidator.IsValidPackageName(pkg));
    }

    [Fact]
    public void SanitizeTextForExport_RedactsSerialsAndHomeDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = $"serial=ABC1234567 path={home}/secret/file.txt";
        var sanitized = PathAndPackageValidator.SanitizeTextForExport(text, redactUserPaths: true, redactSerials: true, new[] { "ABC1234567" });

        Assert.DoesNotContain("ABC1234567", sanitized);
        Assert.Contains("AB***67", sanitized);
        if (!string.IsNullOrEmpty(home))
        {
            Assert.DoesNotContain(home, sanitized);
            Assert.Contains("<USER_HOME>", sanitized);
        }
    }

    [Fact]
    public void ErrorCatalog_ProvidesGuidanceForEveryErrorCode()
    {
        foreach (var code in Enum.GetValues<DexXErrorCode>())
        {
            var g = ErrorCatalog.Get(code);
            Assert.False(string.IsNullOrWhiteSpace(g.Title));
            Assert.False(string.IsNullOrWhiteSpace(g.Explanation));
            Assert.False(string.IsNullOrWhiteSpace(g.RecoverySteps));
        }
    }
}
