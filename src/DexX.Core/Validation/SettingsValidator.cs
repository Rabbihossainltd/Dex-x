using DexX.Core.Models;

namespace DexX.Core.Validation;

public static class SettingsValidator
{
    public static AppSettings ValidateAndNormalize(AppSettings? input, out List<string> warnings)
    {
        warnings = new List<string>();
        var settings = input ?? AppSettings.CreateDefaults();

        if (settings.SchemaVersion <= 0)
        {
            warnings.Add("Missing schema version; upgraded to schema version 1.");
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        }
        else if (settings.SchemaVersion > AppSettings.CurrentSchemaVersion)
        {
            warnings.Add($"Settings schema version {settings.SchemaVersion} is newer than supported version {AppSettings.CurrentSchemaVersion}. Clamping known fields.");
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        }

        settings.Ui ??= new UiSettings();
        settings.Tools ??= new ToolPathSettings();
        settings.Streaming ??= new StreamingSettings();
        settings.Audio ??= new AudioSettings();
        settings.Input ??= new InputSettings();
        settings.Clipboard ??= new ClipboardSettings();
        settings.Paths ??= new PathSettings();
        settings.Privacy ??= new PrivacySettings();

        if (settings.Ui.Theme is not ("Light" or "Dark"))
        {
            warnings.Add($"Invalid theme '{settings.Ui.Theme}'; defaulted to Light.");
            settings.Ui.Theme = "Light";
        }

        settings.Ui.WindowWidth = Math.Clamp(settings.Ui.WindowWidth is > 0 ? settings.Ui.WindowWidth : 1280, 960, 7680);
        settings.Ui.WindowHeight = Math.Clamp(settings.Ui.WindowHeight is > 0 ? settings.Ui.WindowHeight : 800, 600, 4320);

        if (settings.Streaming.MaxSize != 0)
        {
            var clamped = Math.Clamp(settings.Streaming.MaxSize, 320, 4096);
            // scrcpy rounds max_size down to multiple of 8
            clamped &= ~7;
            if (clamped != settings.Streaming.MaxSize)
            {
                warnings.Add($"MaxSize adjusted from {settings.Streaming.MaxSize} to {clamped}.");
                settings.Streaming.MaxSize = clamped;
            }
        }

        var origBitrate = settings.Streaming.VideoBitRateBps;
        settings.Streaming.VideoBitRateBps = Math.Clamp(origBitrate, 500_000, 50_000_000);
        if (origBitrate != settings.Streaming.VideoBitRateBps)
        {
            warnings.Add($"VideoBitRateBps clamped to {settings.Streaming.VideoBitRateBps}.");
        }

        var origFps = settings.Streaming.MaxFps;
        settings.Streaming.MaxFps = Math.Clamp(origFps, 15, 120);
        if (origFps != settings.Streaming.MaxFps)
        {
            warnings.Add($"MaxFps clamped to {settings.Streaming.MaxFps}.");
        }

        settings.Audio.BitRateBps = Math.Clamp(settings.Audio.BitRateBps, 32_000, 320_000);
        settings.Audio.Volume = Math.Clamp(double.IsNaN(settings.Audio.Volume) ? 0.85 : settings.Audio.Volume, 0.0, 1.0);

        settings.Input.MouseSensitivity = Math.Clamp(
            double.IsNaN(settings.Input.MouseSensitivity) || settings.Input.MouseSensitivity <= 0 ? 1.0 : settings.Input.MouseSensitivity,
            0.1,
            5.0);

        if (string.IsNullOrWhiteSpace(settings.Input.ReleaseCaptureShortcut))
        {
            settings.Input.ReleaseCaptureShortcut = "Ctrl+Alt+R";
        }

        if (string.IsNullOrWhiteSpace(settings.Paths.DefaultPhoneDestination) ||
            !PathAndPackageValidator.IsValidAndroidPath(settings.Paths.DefaultPhoneDestination))
        {
            settings.Paths.DefaultPhoneDestination = "/sdcard/Download";
        }

        if (!settings.Clipboard.Enabled)
        {
            settings.Clipboard.SyncDirection = ClipboardSyncDirection.Disabled;
        }

        return settings;
    }
}
