using System.Text.RegularExpressions;
using DexX.Core.Models;

namespace DexX.Device.Adb;

/// <summary>
/// Pure, testable parsers for real ADB CLI outputs.
/// </summary>
public static partial class AdbOutputParser
{
    [GeneratedRegex(@"Android Debug Bridge version\s+([^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AdbVersionRegex();

    [GeneratedRegex(@"(\d+)x(\d+)", RegexOptions.Compiled)]
    private static partial Regex ScreenSizeRegex();

    [GeneratedRegex(@"level:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BatteryLevelRegex();

    [GeneratedRegex(@"package:([a-zA-Z0-9._]+)", RegexOptions.Compiled)]
    private static partial Regex PackageLineRegex();

    public static string? ParseAdbVersion(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var match = AdbVersionRegex().Match(output);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        var firstLine = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return firstLine?.Trim();
    }

    public static IReadOnlyList<AndroidDeviceInfo> ParseDevicesLong(string output)
    {
        var devices = new List<AndroidDeviceInfo>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return devices;
        }

        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) ||
                line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2)
            {
                continue;
            }

            var serial = tokens[0];
            var state = ParseDeviceState(tokens[1]);

            string? product = null;
            string? model = null;
            string? codeName = null;
            string? transportId = null;
            string? usb = null;

            for (var i = 2; i < tokens.Length; i++)
            {
                var token = tokens[i];
                var colon = token.IndexOf(':');
                if (colon <= 0 || colon >= token.Length - 1)
                {
                    continue;
                }

                var key = token[..colon];
                var val = token[(colon + 1)..];
                switch (key)
                {
                    case "product": product = val; break;
                    case "model": model = val.Replace('_', ' '); break;
                    case "device": codeName = val; break;
                    case "transport_id": transportId = val; break;
                    case "usb": usb = val; break;
                }
            }

            devices.Add(new AndroidDeviceInfo
            {
                Serial = serial,
                State = state,
                TransportId = transportId,
                Product = product,
                Model = model,
                DeviceCodeName = codeName,
                UsbDescriptor = usb
            });
        }

        return devices;
    }

    public static AdbDeviceState ParseDeviceState(string rawState) =>
        rawState.Trim().ToLowerInvariant() switch
        {
            "device" => AdbDeviceState.Device,
            "unauthorized" => AdbDeviceState.Unauthorized,
            "offline" => AdbDeviceState.Offline,
            "recovery" => AdbDeviceState.Recovery,
            "sideload" => AdbDeviceState.Sideload,
            "bootloader" => AdbDeviceState.Bootloader,
            "no" => AdbDeviceState.NoPermissions,
            _ => AdbDeviceState.Unknown
        };

    public static (int Width, int Height)? ParseWmSize(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        // Prefer Override size if present, otherwise Physical size.
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var preferred = lines.FirstOrDefault(l => l.Contains("Override size", StringComparison.OrdinalIgnoreCase))
                        ?? lines.FirstOrDefault(l => l.Contains("Physical size", StringComparison.OrdinalIgnoreCase))
                        ?? lines.FirstOrDefault();

        if (preferred is null)
        {
            return null;
        }

        var match = ScreenSizeRegex().Match(preferred);
        if (!match.Success)
        {
            return null;
        }

        if (int.TryParse(match.Groups[1].Value, out var w) && int.TryParse(match.Groups[2].Value, out var h) && w > 0 && h > 0)
        {
            return (w, h);
        }

        return null;
    }

    public static int? ParseBatteryLevel(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var match = BatteryLevelRegex().Match(output);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var level) && level is >= 0 and <= 100)
        {
            return level;
        }

        return null;
    }

    public static IReadOnlyList<InstalledAppInfo> ParsePackageList(string output)
    {
        var apps = new List<InstalledAppInfo>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return apps;
        }

        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = PackageLineRegex().Match(line.Trim());
            if (match.Success)
            {
                var pkg = match.Groups[1].Value;
                var shortLabel = pkg.Split('.').LastOrDefault() ?? pkg;
                apps.Add(new InstalledAppInfo(pkg, shortLabel));
            }
        }

        return apps.OrderBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static DexXErrorCode ClassifyAdbError(string stderr, string stdout)
    {
        var combined = $"{stderr}\n{stdout}".ToLowerInvariant();
        if (combined.Contains("no permissions") || combined.Contains("insufficient permissions"))
        {
            return DexXErrorCode.LinuxUdevPermissionDenied;
        }

        if (combined.Contains("unauthorized"))
        {
            return DexXErrorCode.DeviceUnauthorized;
        }

        if (combined.Contains("offline"))
        {
            return DexXErrorCode.DeviceOffline;
        }

        if (combined.Contains("no devices/emulators found") || combined.Contains("device not found"))
        {
            return DexXErrorCode.NoDeviceConnected;
        }

        if (combined.Contains("no space left on device") || combined.Contains("not enough space"))
        {
            return DexXErrorCode.InsufficientPhoneStorage;
        }

        if (combined.Contains("permission denied") || combined.Contains("read-only file system"))
        {
            return DexXErrorCode.FilePermissionDenied;
        }

        if (combined.Contains("adb server version") && combined.Contains("doesn't match"))
        {
            return DexXErrorCode.AdbVersionConflict;
        }

        if (combined.Contains("cannot connect to daemon") || combined.Contains("daemon not running"))
        {
            return DexXErrorCode.AdbUnresponsive;
        }

        return DexXErrorCode.ActionFailed;
    }
}
