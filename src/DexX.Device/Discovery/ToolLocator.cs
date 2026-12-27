using System.Runtime.InteropServices;

namespace DexX.Device.Discovery;

/// <summary>
/// Discovers external runtime binaries (adb, scrcpy-server, ffmpeg) without hard-coded machine paths.
/// Precedence: custom user setting -> bundled tools/ folder -> standard platform locations -> PATH.
/// </summary>
public static class ToolLocator
{
    public static string? FindAdb(string? customPath = null) =>
        FindExecutable(
            customPath,
            OperatingSystem.IsWindows() ? "adb.exe" : "adb",
            GetPlatformAdbExtraCandidates());

    public static string? FindFfmpeg(string? customPath = null) =>
        FindExecutable(
            customPath,
            OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg",
            GetPlatformFfmpegExtraCandidates());

    public static string? FindScrcpyServer(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        var env = Environment.GetEnvironmentVariable("SCRCPY_SERVER_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return env;
        }

        var baseDir = AppContext.BaseDirectory;
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "tools", "scrcpy-server"),
            Path.Combine(baseDir, "tools", "scrcpy-server.jar"),
            Path.Combine(baseDir, "scrcpy-server"),
            Path.Combine(baseDir, "scrcpy-server.jar"),
            Path.Combine(Environment.CurrentDirectory, "tools", "scrcpy-server"),
            Path.Combine(Environment.CurrentDirectory, "tools", "scrcpy-server.jar")
        };

        if (OperatingSystem.IsLinux())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add("/usr/share/scrcpy/scrcpy-server");
            candidates.Add("/usr/local/share/scrcpy/scrcpy-server");
            candidates.Add(Path.Combine(home, ".local", "share", "DEX-X", "tools", "scrcpy-server"));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static string? FindExecutable(string? customPath, string fileName, IEnumerable<string>? extraCandidates = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        var baseDir = AppContext.BaseDirectory;
        var localCandidates = new[]
        {
            Path.Combine(baseDir, "tools", fileName),
            Path.Combine(baseDir, "tools", "platform-tools", fileName),
            Path.Combine(baseDir, "tools", "ffmpeg", "bin", fileName),
            Path.Combine(baseDir, fileName),
            Path.Combine(Environment.CurrentDirectory, "tools", fileName),
            Path.Combine(Environment.CurrentDirectory, "tools", "platform-tools", fileName),
            Path.Combine(Environment.CurrentDirectory, "tools", "ffmpeg", "bin", fileName)
        };

        var localMatch = localCandidates.FirstOrDefault(File.Exists);
        if (localMatch is not null)
        {
            return localMatch;
        }

        if (extraCandidates is not null)
        {
            var extraMatch = extraCandidates.FirstOrDefault(File.Exists);
            if (extraMatch is not null)
            {
                return extraMatch;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            var separator = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ';' : ':';
            foreach (var segment in pathEnv.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    var candidate = Path.Combine(segment.Trim('"'), fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> GetPlatformAdbExtraCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                yield return Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe");
                yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "adb.exe");
            }

            var androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
            if (!string.IsNullOrEmpty(androidHome))
            {
                yield return Path.Combine(androidHome, "platform-tools", "adb.exe");
            }

            yield return @"C:\platform-tools\adb.exe";
            yield break;
        }

        if (OperatingSystem.IsLinux())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME") ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
            if (!string.IsNullOrEmpty(androidHome))
            {
                yield return Path.Combine(androidHome, "platform-tools", "adb");
            }

            yield return Path.Combine(home, "Android", "Sdk", "platform-tools", "adb");
            yield return Path.Combine(home, ".local", "share", "DEX-X", "tools", "platform-tools", "adb");
            yield return Path.Combine(home, ".local", "bin", "adb");
            yield return "/opt/android-sdk/platform-tools/adb";
            yield return "/usr/local/bin/adb";
            yield return "/usr/bin/adb";
        }
    }

    private static IEnumerable<string> GetPlatformFfmpegExtraCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "ffmpeg.exe");
            }

            yield return @"C:\ffmpeg\bin\ffmpeg.exe";
            yield break;
        }

        if (OperatingSystem.IsLinux())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, ".local", "share", "DEX-X", "tools", "ffmpeg");
            yield return Path.Combine(home, ".local", "bin", "ffmpeg");
            yield return "/usr/local/bin/ffmpeg";
            yield return "/usr/bin/ffmpeg";
        }
    }
}
