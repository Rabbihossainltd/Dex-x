using System.Text.Json;
using System.Text.Json.Serialization;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Input.Mapping;
using DexX.Input.Models;

namespace DexX.Input.Profiles;

/// <summary>
/// Persists versioned JSON control profiles with strict import validation.
/// Intentionally does not fabricate fake game presets (FR-092).
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _profilesDirectory;
    private readonly ILoggerService? _logger;

    public string ProfilesDirectory => _profilesDirectory;

    public ProfileStore(string profilesDirectory, ILoggerService? logger = null)
    {
        _profilesDirectory = profilesDirectory;
        _logger = logger;
        Directory.CreateDirectory(_profilesDirectory);
    }

    public IReadOnlyList<ControlProfile> LoadAll(out List<string> warnings)
    {
        warnings = new List<string>();
        var list = new List<ControlProfile>();
        if (!Directory.Exists(_profilesDirectory))
        {
            return list;
        }

        foreach (var file in Directory.GetFiles(_profilesDirectory, "*.json").OrderBy(f => f))
        {
            try
            {
                var profile = ReadValidatedFile(file);
                list.Add(profile);
            }
            catch (DexXException ex)
            {
                warnings.Add($"Skipped invalid profile '{Path.GetFileName(file)}': {ex.Message}");
                _logger?.Log(LogSeverity.Warning, "Profiles", $"Skipped invalid profile '{Path.GetFileName(file)}'.", ex.Message);
            }
        }

        return list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Save(ControlProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        MappingValidator.EnsureValid(profile);
        profile.UpdatedAt = DateTimeOffset.UtcNow;

        var path = GetProfilePath(profile.Id);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(profile, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
        _logger?.Log(LogSeverity.Info, "Profiles", $"Saved control profile '{profile.Name}' ({profile.Controls.Count} controls).");
    }

    public void Delete(string profileId)
    {
        var path = GetProfilePath(profileId);
        if (File.Exists(path))
        {
            File.Delete(path);
            _logger?.Log(LogSeverity.Info, "Profiles", $"Deleted control profile ID '{profileId}'.");
        }
    }

    public void ExportProfile(ControlProfile profile, string targetPath)
    {
        MappingValidator.EnsureValid(profile);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(profile, JsonOptions));
        File.Move(tmp, targetPath, overwrite: true);
    }

    public ControlProfile ImportProfile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, "Profile file does not exist.");
        }

        var profile = ReadValidatedFile(sourcePath);
        // Assign a fresh ID on import so existing profiles are never silently overwritten.
        profile.Id = Guid.NewGuid().ToString("N");
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        Save(profile);
        return profile;
    }

    private static ControlProfile ReadValidatedFile(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            if (json.Length > 512 * 1024)
            {
                throw new DexXException(DexXErrorCode.InvalidProfile, "Profile file exceeds maximum size (512 KiB).");
            }

            var profile = JsonSerializer.Deserialize<ControlProfile>(json, JsonOptions);
            MappingValidator.EnsureValid(profile!);
            return profile!;
        }
        catch (JsonException ex)
        {
            throw new DexXException(DexXErrorCode.InvalidProfile, $"Malformed profile JSON: {ex.Message}", ex);
        }
    }

    private string GetProfilePath(string profileId)
    {
        var safeId = new string(profileId.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(safeId))
        {
            throw new DexXException(DexXErrorCode.InvalidProfile, "Invalid profile identifier.");
        }

        return Path.Combine(_profilesDirectory, $"{safeId}.json");
    }
}

/// <summary>
/// Bounded snapshot undo/redo stack for the mapping editor (FR-085).
/// </summary>
public sealed class MappingUndoStack
{
    private readonly Stack<ControlProfile> _undo = new();
    private readonly Stack<ControlProfile> _redo = new();
    private readonly int _maxDepth;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public MappingUndoStack(int maxDepth = 50)
    {
        _maxDepth = Math.Max(5, maxDepth);
    }

    public void RecordSnapshot(ControlProfile current)
    {
        _undo.Push(current.Clone());
        if (_undo.Count > _maxDepth)
        {
            var keep = _undo.Take(_maxDepth).Reverse().ToArray();
            _undo.Clear();
            foreach (var item in keep) _undo.Push(item);
        }

        _redo.Clear();
    }

    public ControlProfile? Undo(ControlProfile current)
    {
        if (_undo.Count == 0)
        {
            return null;
        }

        _redo.Push(current.Clone());
        return _undo.Pop();
    }

    public ControlProfile? Redo(ControlProfile current)
    {
        if (_redo.Count == 0)
        {
            return null;
        }

        _undo.Push(current.Clone());
        return _redo.Pop();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
