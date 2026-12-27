using System.Runtime.InteropServices;

namespace DexX.Platform;

public interface IPlatformPaths
{
    string ConfigDirectory { get; }
    string DataDirectory { get; }
    string LogsDirectory { get; }
    string ProfilesDirectory { get; }
    string DefaultScreenshotsDirectory { get; }
    string DefaultRecordingsDirectory { get; }
    string DefaultDownloadsDirectory { get; }
}

/// <summary>
/// Resolves standard OS directories: Windows LocalApplicationData/MyPictures/MyVideos
/// and Linux XDG Base Directory paths without hard-coded machine locations.
/// </summary>
public sealed class PlatformPaths : IPlatformPaths
{
    public string ConfigDirectory { get; }
    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string ProfilesDirectory { get; }
    public string DefaultScreenshotsDirectory { get; }
    public string DefaultRecordingsDirectory { get; }
    public string DefaultDownloadsDirectory { get; }

    public PlatformPaths()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDirectory = Path.Combine(localAppData, "DEX-X");
            ConfigDirectory = DataDirectory;
            DefaultScreenshotsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DEX-X Screenshots");
            DefaultRecordingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "DEX-X Recordings");
            DefaultDownloadsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var xdgConfig = GetNonEmptyEnv("XDG_CONFIG_HOME") ?? Path.Combine(home, ".config");
            var xdgData = GetNonEmptyEnv("XDG_DATA_HOME") ?? Path.Combine(home, ".local", "share");
            ConfigDirectory = Path.Combine(xdgConfig, "DEX-X");
            DataDirectory = Path.Combine(xdgData, "DEX-X");
            DefaultScreenshotsDirectory = Path.Combine(GetNonEmptyEnv("XDG_PICTURES_DIR") ?? Path.Combine(home, "Pictures"), "DEX-X Screenshots");
            DefaultRecordingsDirectory = Path.Combine(GetNonEmptyEnv("XDG_VIDEOS_DIR") ?? Path.Combine(home, "Videos"), "DEX-X Recordings");
            DefaultDownloadsDirectory = GetNonEmptyEnv("XDG_DOWNLOAD_DIR") ?? Path.Combine(home, "Downloads");
        }

        LogsDirectory = Path.Combine(DataDirectory, "logs");
        ProfilesDirectory = Path.Combine(DataDirectory, "profiles");
    }

    private static string? GetNonEmptyEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

public enum DisplaySessionKind
{
    WindowsDesktop,
    LinuxX11,
    LinuxWayland,
    LinuxXWayland,
    HeadlessOrUnknown
}

public interface IDisplayServerInfo
{
    DisplaySessionKind SessionKind { get; }
    string Description { get; }
    bool SupportsReliableRelativeMouseLook { get; }
    string? LimitationNote { get; }
}

/// <summary>
/// Detects active host display session (Windows, Linux X11, Linux Wayland, or XWayland)
/// and surfaces honest capability notes rather than promising unsupported compositor features.
/// </summary>
public sealed class DisplayServerInfo : IDisplayServerInfo
{
    public DisplaySessionKind SessionKind { get; }
    public string Description { get; }
    public bool SupportsReliableRelativeMouseLook { get; }
    public string? LimitationNote { get; }

    public DisplayServerInfo(DisplaySessionKind kind, string description, bool supportsRelMouse, string? note)
    {
        SessionKind = kind;
        Description = description;
        SupportsReliableRelativeMouseLook = supportsRelMouse;
        LimitationNote = note;
    }

    public static DisplayServerInfo Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return new DisplayServerInfo(
                DisplaySessionKind.WindowsDesktop,
                "Windows Desktop",
                true,
                "Relative mouse-look uses best-effort touch pan; behavior varies by Android game.");
        }

        if (OperatingSystem.IsLinux())
        {
            var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
            var xdgSession = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE")?.ToLowerInvariant();
            var x11Display = Environment.GetEnvironmentVariable("DISPLAY");
            var forceX11 = string.Equals(Environment.GetEnvironmentVariable("AVALONIA_USE_X11"), "1", StringComparison.Ordinal);

            if (!string.IsNullOrWhiteSpace(waylandDisplay) || xdgSession == "wayland")
            {
                if (forceX11 && !string.IsNullOrWhiteSpace(x11Display))
                {
                    return new DisplayServerInfo(
                        DisplaySessionKind.LinuxXWayland,
                        $"Linux XWayland (AVALONIA_USE_X11=1, DISPLAY={x11Display})",
                        true,
                        "Running under XWayland fallback. If input or scaling misbehaves, try native Wayland without AVALONIA_USE_X11=1.");
                }

                return new DisplayServerInfo(
                    DisplaySessionKind.LinuxWayland,
                    $"Linux Wayland ({waylandDisplay ?? xdgSession})",
                    false,
                    "Wayland compositors may restrict pointer lock/warping for relative mouse-look and window placement. Tap/key/D-pad controls work normally; set AVALONIA_USE_X11=1 for XWayland fallback if needed.");
            }

            if (!string.IsNullOrWhiteSpace(x11Display) || xdgSession == "x11")
            {
                return new DisplayServerInfo(
                    DisplaySessionKind.LinuxX11,
                    $"Linux X11 (DISPLAY={x11Display ?? ":0"})",
                    true,
                    "Relative mouse-look uses best-effort touch pan; behavior varies by Android game.");
            }

            return new DisplayServerInfo(
                DisplaySessionKind.HeadlessOrUnknown,
                "Linux (No DISPLAY/WAYLAND_DISPLAY detected)",
                false,
                "No graphical X11 or Wayland session detected.");
        }

        return new DisplayServerInfo(
            DisplaySessionKind.HeadlessOrUnknown,
            RuntimeInformation.OSDescription,
            false,
            "Untested host operating system.");
    }
}

public static class HardwareAccelProbe
{
    public static (bool VaapiAvailable, string Summary) ProbeLinuxVaapi()
    {
        if (!OperatingSystem.IsLinux())
        {
            return (false, "Not a Linux host.");
        }

        try
        {
            if (!Directory.Exists("/dev/dri"))
            {
                return (false, "No /dev/dri render device found; software CPU decoding will be used.");
            }

            var renderNodes = Directory.GetFiles("/dev/dri", "renderD*");
            if (renderNodes.Length == 0)
            {
                return (false, "No /dev/dri/renderD* node found; software CPU decoding will be used.");
            }

            foreach (var node in renderNodes)
            {
                try
                {
                    using var _ = File.Open(node, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    return (true, $"VAAPI render node accessible ({node}).");
                }
                catch (UnauthorizedAccessException)
                {
                    return (false, $"Render node {node} exists but user lacks permission (add user to 'render'/'video' group).");
                }
                catch (IOException)
                {
                }
            }

            return (false, "No readable /dev/dri/renderD* node; software CPU decoding will be used.");
        }
        catch (Exception ex)
        {
            return (false, $"VAAPI probe failed: {ex.Message}");
        }
    }
}
