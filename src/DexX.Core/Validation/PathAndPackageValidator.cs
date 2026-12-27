using System.Text.RegularExpressions;
using DexX.Core.Models;

namespace DexX.Core.Validation;

public static partial class PathAndPackageValidator
{
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$", RegexOptions.Compiled)]
    private static partial Regex AndroidPackageRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._\-:]+$", RegexOptions.Compiled)]
    private static partial Regex SafeSerialRegex();

    public static bool IsValidPackageName(string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName) || packageName.Length > 200)
        {
            return false;
        }

        return AndroidPackageRegex().IsMatch(packageName.Trim());
    }

    public static bool IsValidSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial) || serial.Length > 128)
        {
            return false;
        }

        return SafeSerialRegex().IsMatch(serial);
    }

    public static bool IsValidAndroidPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (!path.StartsWith('/'))
        {
            return false;
        }

        if (path.Contains('\0') || path.Contains('\r') || path.Contains('\n'))
        {
            return false;
        }

        return true;
    }

    public static string SanitizeFileName(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "file" : cleaned;
    }

    public static string CombineAndroidPath(string directory, string fileName)
    {
        var trimmedDir = directory.TrimEnd('/');
        if (string.IsNullOrEmpty(trimmedDir))
        {
            trimmedDir = "/";
        }

        var safeName = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrEmpty(safeName) || safeName is "." or "..")
        {
            throw new DexXException(DexXErrorCode.InvalidPath, $"Invalid file name: '{fileName}'.");
        }

        return trimmedDir == "/" ? $"/{safeName}" : $"{trimmedDir}/{safeName}";
    }

    public static string ResolveUniqueLocalPath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    public static string SanitizeTextForExport(string text, bool redactUserPaths, bool redactSerials, IEnumerable<string>? knownSerials = null)
    {
        var result = text;

        if (redactSerials && knownSerials is not null)
        {
            foreach (var serial in knownSerials.Where(s => !string.IsNullOrWhiteSpace(s)).OrderByDescending(s => s.Length))
            {
                result = result.Replace(serial, AndroidDeviceInfo.MaskSerial(serial), StringComparison.Ordinal);
            }
        }

        if (redactUserPaths)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                result = result.Replace(home, "<USER_HOME>", StringComparison.OrdinalIgnoreCase);
            }

            var userName = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            {
                result = result.Replace($@"Users\{userName}", @"Users\<USER>", StringComparison.OrdinalIgnoreCase);
                result = result.Replace($"/home/{userName}", "/home/<USER>", StringComparison.OrdinalIgnoreCase);
            }
        }

        return result;
    }

    /// <summary>
    /// Rejects shell metacharacters for values passed to Android app_process arguments.
    /// </summary>
    public static bool IsSafeAndroidToken(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ':' or '/' or '@' or '=')
            {
                continue;
            }

            return false;
        }

        return true;
    }
}
