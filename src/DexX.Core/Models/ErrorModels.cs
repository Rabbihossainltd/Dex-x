namespace DexX.Core.Models;

public enum DexXErrorCode
{
    Unknown,
    AdbMissing,
    AdbUnresponsive,
    AdbVersionConflict,
    NoDeviceConnected,
    DeviceUnauthorized,
    DeviceOffline,
    LinuxUdevPermissionDenied,
    UsbCableOrDriverIssue,
    PhoneScreenLocked,
    ScrcpyServerMissing,
    ScrcpyServerFailedToStart,
    ScrcpyVersionMismatch,
    FfmpegMissing,
    UnsupportedCodec,
    HardwareDecoderUnavailable,
    DecoderFailed,
    AudioUnsupported,
    StreamStartupFailed,
    StreamDisconnected,
    InsufficientPhoneStorage,
    FilePermissionDenied,
    FileConflict,
    FileTransferCancelled,
    InvalidPath,
    InvalidProfile,
    InvalidSettings,
    ActionFailed,
    RecordingFailed
}

public enum ErrorSeverity
{
    Info,
    Warning,
    Error,
    Critical
}

public sealed record ErrorGuidance(
    DexXErrorCode Code,
    string Title,
    string Explanation,
    string RecoverySteps,
    ErrorSeverity Severity);

public sealed class DexXException : Exception
{
    public DexXErrorCode Code { get; }
    public ErrorGuidance Guidance { get; }

    public DexXException(DexXErrorCode code, string? details = null, Exception? innerException = null)
        : base(details ?? ErrorCatalog.Get(code).Explanation, innerException)
    {
        Code = code;
        Guidance = ErrorCatalog.Get(code);
    }
}

public static class ErrorCatalog
{
    private static readonly IReadOnlyDictionary<DexXErrorCode, ErrorGuidance> Catalog =
        new Dictionary<DexXErrorCode, ErrorGuidance>
        {
            [DexXErrorCode.AdbMissing] = new(
                DexXErrorCode.AdbMissing,
                "ADB Executable Not Found",
                OperatingSystem.IsWindows()
                    ? "Android Debug Bridge (adb.exe) was not found in the tools folder, custom path, WinGet directory, or system PATH."
                    : "Android Debug Bridge (adb) was not found in the tools folder, custom path, Android SDK folder, or system PATH.",
                OperatingSystem.IsWindows()
                    ? "Run scripts/fetch-runtime-tools.ps1 or install Android SDK Platform-Tools, then select adb.exe in Settings > Tools."
                    : "Install Android Platform-Tools (e.g. 'sudo apt install adb' / 'sudo dnf install android-tools' / 'sudo pacman -S android-tools') or run scripts/fetch-runtime-tools.sh, then verify in Settings > Tools.",
                ErrorSeverity.Critical),
            [DexXErrorCode.LinuxUdevPermissionDenied] = new(
                DexXErrorCode.LinuxUdevPermissionDenied,
                "Linux USB Permission Denied (udev)",
                "ADB sees the USB device, but your Linux user lacks udev permission to access it (no permissions).",
                "Do NOT run DEX-X as root. Install android-udev-rules or add a rule in /etc/udev/rules.d/51-android.rules (MODE=\"0666\", GROUP=\"plugdev\"), run 'sudo udevadm control --reload-rules && sudo udevadm trigger', add your user to 'plugdev', then reconnect the USB cable.",
                ErrorSeverity.Warning),
            [DexXErrorCode.AdbUnresponsive] = new(
                DexXErrorCode.AdbUnresponsive,
                "ADB Server Not Responding",
                "The ADB command timed out or failed to communicate with the local ADB server.",
                "Check if another tool is holding port 5037. You can explicitly restart the ADB server from Diagnostics (this affects other ADB tools).",
                ErrorSeverity.Error),
            [DexXErrorCode.AdbVersionConflict] = new(
                DexXErrorCode.AdbVersionConflict,
                "Multiple / Conflicting ADB Versions",
                "The running ADB server version does not match the adb.exe binary configured for DEX-X.",
                "Close other emulators or Android tools running an older ADB server, or point DEX-X to the same adb.exe installation.",
                ErrorSeverity.Warning),
            [DexXErrorCode.NoDeviceConnected] = new(
                DexXErrorCode.NoDeviceConnected,
                "No Android Device Detected",
                "ADB is working, but no Android phone is currently visible over USB.",
                "Use a USB data cable (not charge-only), plug directly into a PC USB port, enable USB debugging in Developer Options, and switch USB mode to File Transfer (MTP).",
                ErrorSeverity.Info),
            [DexXErrorCode.DeviceUnauthorized] = new(
                DexXErrorCode.DeviceUnauthorized,
                "USB Debugging Authorization Required",
                "Your Android phone is detected, but has not trusted this PC yet.",
                "Unlock your phone and tap Allow on the 'Allow USB debugging?' RSA fingerprint prompt. Revoke authorizations in Developer Options if no prompt appears.",
                ErrorSeverity.Warning),
            [DexXErrorCode.DeviceOffline] = new(
                DexXErrorCode.DeviceOffline,
                "Device Reported Offline",
                "ADB sees the phone, but the USB transport is offline or stalled.",
                "Reconnect the USB cable directly to a rear/motherboard port, toggle USB debugging off and back on, or try a different data cable.",
                ErrorSeverity.Warning),
            [DexXErrorCode.UsbCableOrDriverIssue] = new(
                DexXErrorCode.UsbCableOrDriverIssue,
                "USB Cable or Driver Issue",
                "Windows may be missing the OEM USB/ADB driver or the cable may only carry charging power.",
                "Try another known-good data cable, avoid unpowered USB hubs, and check Windows Device Manager for unrecognized Android/ADB devices.",
                ErrorSeverity.Warning),
            [DexXErrorCode.PhoneScreenLocked] = new(
                DexXErrorCode.PhoneScreenLocked,
                "Phone Screen Locked",
                "The phone lock screen or a system dialog may be blocking authorization or app interaction.",
                "Unlock the Android device physically and dismiss any blocking prompts.",
                ErrorSeverity.Warning),
            [DexXErrorCode.ScrcpyServerMissing] = new(
                DexXErrorCode.ScrcpyServerMissing,
                "scrcpy-server Missing",
                "The scrcpy-server (v3.1) JAR required for live screen streaming and control was not found.",
                "Run scripts/fetch-runtime-tools.ps1 or place scrcpy-server v3.1 inside the tools folder, or browse to it in Settings > Tools.",
                ErrorSeverity.Critical),
            [DexXErrorCode.ScrcpyServerFailedToStart] = new(
                DexXErrorCode.ScrcpyServerFailedToStart,
                "Streaming Server Failed to Start",
                "The scrcpy-server helper on the Android phone exited unexpectedly or rejected the session.",
                "Check Diagnostics logs for Android stderr output. Lower resolution/bitrate, verify USB debugging stays enabled, and confirm the server version is 3.1.",
                ErrorSeverity.Error),
            [DexXErrorCode.ScrcpyVersionMismatch] = new(
                DexXErrorCode.ScrcpyVersionMismatch,
                "scrcpy-server Version Mismatch",
                "The configured scrcpy-server binary does not match protocol version 3.1 required by this build of DEX-X.",
                "Provide the official scrcpy-server release v3.1. Mixing protocol versions is intentionally rejected to prevent silent corruption.",
                ErrorSeverity.Error),
            [DexXErrorCode.FfmpegMissing] = new(
                DexXErrorCode.FfmpegMissing,
                "FFmpeg Executable Not Found",
                "ffmpeg.exe is required for live H.264/H.265/audio decoding and screen recording, but was not found.",
                "Run scripts/fetch-runtime-tools.ps1, install FFmpeg via WinGet, or browse to ffmpeg.exe in Settings > Tools.",
                ErrorSeverity.Critical),
            [DexXErrorCode.UnsupportedCodec] = new(
                DexXErrorCode.UnsupportedCodec,
                "Unsupported Video or Audio Codec",
                "The phone encoder or local FFmpeg build does not support the requested codec.",
                "Switch Video Codec to H.264 in Settings > Streaming and retry.",
                ErrorSeverity.Error),
            [DexXErrorCode.HardwareDecoderUnavailable] = new(
                DexXErrorCode.HardwareDecoderUnavailable,
                "Hardware Decoder Unavailable",
                "The requested Windows hardware accelerator (e.g. D3D11VA/DXVA2/QSV/CUDA) is unavailable on this GPU/driver.",
                "DEX-X will fall back to software decoding. Use the Low-Resource preset (720p, 30 FPS) for smoother performance on older CPUs.",
                ErrorSeverity.Warning),
            [DexXErrorCode.DecoderFailed] = new(
                DexXErrorCode.DecoderFailed,
                "Video Decoder Error",
                "The video decoder process exited or could not decode incoming frames.",
                "Review Diagnostics logs. Switch Decoder to Software Only and lower Max Size / Bitrate.",
                ErrorSeverity.Error),
            [DexXErrorCode.AudioUnsupported] = new(
                DexXErrorCode.AudioUnsupported,
                "Audio Capture Unsupported on This Device",
                "Android audio streaming requires Android 11+ and OEM support. The phone reported audio disabled or unavailable.",
                "Video streaming and controls remain active. Disable audio in Settings or play sound directly from the phone speaker/headphones.",
                ErrorSeverity.Warning),
            [DexXErrorCode.StreamStartupFailed] = new(
                DexXErrorCode.StreamStartupFailed,
                "Stream Startup Failed",
                "DEX-X could not establish the video/control stream tunnel with the phone.",
                "Verify USB stability, close any other running scrcpy instance, and click Connect again.",
                ErrorSeverity.Error),
            [DexXErrorCode.StreamDisconnected] = new(
                DexXErrorCode.StreamDisconnected,
                "Stream Disconnected",
                "The live connection to the Android phone was interrupted (cable removed, phone rebooted, or server stopped).",
                "All held inputs have been released. Reconnect the USB cable and click Reconnect.",
                ErrorSeverity.Warning),
            [DexXErrorCode.InsufficientPhoneStorage] = new(
                DexXErrorCode.InsufficientPhoneStorage,
                "Insufficient Storage Space",
                "The destination does not have enough free storage space to complete the transfer or recording.",
                "Free up space on the destination drive or phone storage and retry.",
                ErrorSeverity.Error),
            [DexXErrorCode.FilePermissionDenied] = new(
                DexXErrorCode.FilePermissionDenied,
                "Permission Denied",
                "Android or Windows denied access to the selected file or directory (scoped storage restricts /Android/data and system paths).",
                "Choose an accessible folder such as /sdcard/Download on Android or a writable user folder on Windows.",
                ErrorSeverity.Error),
            [DexXErrorCode.FileConflict] = new(
                DexXErrorCode.FileConflict,
                "Destination File Already Exists",
                "A file already exists at the destination path. DEX-X does not silently overwrite files.",
                "Choose Rename, Overwrite, or Cancel in the transfer dialog.",
                ErrorSeverity.Warning),
            [DexXErrorCode.FileTransferCancelled] = new(
                DexXErrorCode.FileTransferCancelled,
                "File Transfer Cancelled",
                "The transfer was cancelled before completion. Any temporary partial file has been cleaned up.",
                "Start a new transfer when ready.",
                ErrorSeverity.Info),
            [DexXErrorCode.InvalidPath] = new(
                DexXErrorCode.InvalidPath,
                "Invalid Path or Package Name",
                "The provided path or Android package identifier failed validation.",
                "Use a valid local path or Android package name (e.g. com.example.game).",
                ErrorSeverity.Warning),
            [DexXErrorCode.InvalidProfile] = new(
                DexXErrorCode.InvalidProfile,
                "Invalid Control Mapping Profile",
                "The profile file is malformed, uses an unsupported schema version, or contains unsafe/out-of-range values.",
                "Select another profile or fix/re-export the profile JSON. No changes were applied.",
                ErrorSeverity.Warning),
            [DexXErrorCode.InvalidSettings] = new(
                DexXErrorCode.InvalidSettings,
                "Settings File Recovered",
                "The saved settings file was corrupt or invalid. DEX-X preserved a backup and restored safe defaults.",
                "Re-apply any custom tool paths or streaming preferences in Settings.",
                ErrorSeverity.Warning),
            [DexXErrorCode.ActionFailed] = new(
                DexXErrorCode.ActionFailed,
                "Device Action Failed",
                "The connected Android device did not complete the requested action.",
                "Ensure the screen is unlocked and inspect Diagnostics logs for the exact device response.",
                ErrorSeverity.Warning),
            [DexXErrorCode.RecordingFailed] = new(
                DexXErrorCode.RecordingFailed,
                "Screen Recording Failed",
                "FFmpeg failed to open or finalize the output recording file.",
                "Check disk space, output folder permissions, and verify ffmpeg.exe is valid.",
                ErrorSeverity.Error)
        };

    public static ErrorGuidance Get(DexXErrorCode code) =>
        Catalog.TryGetValue(code, out var guidance)
            ? guidance
            : new ErrorGuidance(
                DexXErrorCode.Unknown,
                "Unexpected Error",
                "An unexpected error occurred.",
                "Inspect the Diagnostics log for technical details.",
                ErrorSeverity.Error);
}
