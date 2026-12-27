using DexX.Core.Models;
using DexX.Core.Validation;
using DexX.Input.Models;

namespace DexX.Input.Mapping;

public static class MappingValidator
{
    private const int MaxControlsPerProfile = 128;

    public static IReadOnlyList<BindingConflict> DetectConflicts(ControlProfile profile)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var control in profile.Controls)
        {
            foreach (var binding in control.GetActiveBindings())
            {
                if (!map.TryGetValue(binding, out var labels))
                {
                    labels = new List<string>();
                    map[binding] = labels;
                }

                labels.Add(string.IsNullOrWhiteSpace(control.Label) ? control.Type.ToString() : control.Label);
            }
        }

        return map
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => new BindingConflict(kv.Key, kv.Value.AsReadOnly()))
            .OrderBy(c => c.Binding, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<string> ValidateProfile(ControlProfile? profile)
    {
        var errors = new List<string>();
        if (profile is null)
        {
            errors.Add("Profile JSON is empty or null.");
            return errors;
        }

        if (profile.SchemaVersion <= 0 || profile.SchemaVersion > ControlProfile.CurrentSchemaVersion)
        {
            errors.Add($"Unsupported profile schema version: {profile.SchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > 100)
        {
            errors.Add("Profile name must be between 1 and 100 characters.");
        }

        if (!string.IsNullOrWhiteSpace(profile.PackageName) && !PathAndPackageValidator.IsValidPackageName(profile.PackageName))
        {
            errors.Add($"Invalid Android package name: '{profile.PackageName}'.");
        }

        if (profile.Controls is null)
        {
            errors.Add("Profile controls collection is missing.");
            return errors;
        }

        if (profile.Controls.Count > MaxControlsPerProfile)
        {
            errors.Add($"Profile exceeds maximum allowed controls ({MaxControlsPerProfile}).");
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in profile.Controls)
        {
            if (c is null)
            {
                errors.Add("Profile contains a null control entry.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(c.Id) || !seenIds.Add(c.Id))
            {
                errors.Add($"Duplicate or missing control ID for '{c.Label}'.");
            }

            if (double.IsNaN(c.X) || double.IsInfinity(c.X) || c.X < 0.0 || c.X > 1.0 ||
                double.IsNaN(c.Y) || double.IsInfinity(c.Y) || c.Y < 0.0 || c.Y > 1.0)
            {
                errors.Add($"Control '{c.Label}' has out-of-range coordinates ({c.X:F3}, {c.Y:F3}). Expected [0.0..1.0].");
            }

            if (double.IsNaN(c.Radius) || double.IsInfinity(c.Radius) || c.Radius < 0.015 || c.Radius > 0.35)
            {
                errors.Add($"Control '{c.Label}' has invalid radius ({c.Radius:F3}). Expected [0.015..0.35].");
            }

            if (c.Type == MappingControlType.RepeatedTap && (c.RepeatIntervalMs < 40 || c.RepeatIntervalMs > 5000))
            {
                errors.Add($"Control '{c.Label}' repeat interval ({c.RepeatIntervalMs} ms) must be between 40 and 5000 ms.");
            }

            foreach (var binding in c.GetActiveBindings())
            {
                if (!IsSafeBindingToken(binding))
                {
                    errors.Add($"Control '{c.Label}' contains invalid binding token '{binding}'.");
                }
            }
        }

        return errors;
    }

    public static void EnsureValid(ControlProfile profile)
    {
        var errors = ValidateProfile(profile);
        if (errors.Count > 0)
        {
            throw new DexXException(DexXErrorCode.InvalidProfile, string.Join(" ", errors));
        }
    }

    private static bool IsSafeBindingToken(string token)
    {
        if (token.Length is 0 or > 40)
        {
            return false;
        }

        foreach (var ch in token)
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '_')
            {
                continue;
            }

            return false;
        }

        return token.StartsWith("Key.", StringComparison.OrdinalIgnoreCase) ||
               token.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase);
    }
}
