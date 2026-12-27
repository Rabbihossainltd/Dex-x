using System.Text.Json;
using System.Text.Json.Serialization;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Validation;

namespace DexX.Core.Services;

public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _lock = new();
    private readonly ILoggerService? _logger;

    public string SettingsFilePath { get; }

    public JsonSettingsStore(string settingsDirectory, ILoggerService? logger = null)
    {
        Directory.CreateDirectory(settingsDirectory);
        SettingsFilePath = Path.Combine(settingsDirectory, "settings.json");
        _logger = logger;
    }

    public AppSettings Load(out string? recoveryNotice)
    {
        recoveryNotice = null;
        lock (_lock)
        {
            if (!File.Exists(SettingsFilePath))
            {
                var defaults = AppSettings.CreateDefaults();
                SaveInternal(defaults);
                return defaults;
            }

            try
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                var validated = SettingsValidator.ValidateAndNormalize(loaded, out var warnings);
                if (warnings.Count > 0)
                {
                    recoveryNotice = string.Join(" ", warnings);
                    _logger?.Log(LogSeverity.Warning, "Settings", "Settings normalized on load.", recoveryNotice);
                    SaveInternal(validated);
                }

                return validated;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
            {
                var backupPath = $"{SettingsFilePath}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.bak";
                try
                {
                    File.Copy(SettingsFilePath, backupPath, overwrite: true);
                }
                catch (IOException)
                {
                    // Best-effort backup; never crash during recovery.
                }

                recoveryNotice = $"Saved settings were unreadable and safe defaults were restored. Backup saved to: {Path.GetFileName(backupPath)}";
                _logger?.Log(LogSeverity.Warning, "Settings", recoveryNotice, exception: ex);

                var defaults = AppSettings.CreateDefaults();
                SaveInternal(defaults);
                return defaults;
            }
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lock)
        {
            var normalized = SettingsValidator.ValidateAndNormalize(settings, out _);
            SaveInternal(normalized);
        }
    }

    public AppSettings ResetToDefaults()
    {
        lock (_lock)
        {
            var defaults = AppSettings.CreateDefaults();
            SaveInternal(defaults);
            _logger?.Log(LogSeverity.Info, "Settings", "User settings reset to defaults.");
            return defaults;
        }
    }

    public void Export(AppSettings settings, string targetPath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, "Export path cannot be empty.");
        }

        // Export preferences without device serial identifier (FR-154 / FR-153).
        var clone = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)
                    ?? AppSettings.CreateDefaults();
        clone.Ui.LastSelectedDeviceSerial = null;
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        AtomicWrite(targetPath, JsonSerializer.Serialize(clone, JsonOptions));
    }

    public AppSettings Import(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, "Settings import file does not exist.");
        }

        try
        {
            var json = File.ReadAllText(sourcePath);
            var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (parsed is null)
            {
                throw new DexXException(DexXErrorCode.InvalidSettings, "Settings file is empty or null.");
            }

            var validated = SettingsValidator.ValidateAndNormalize(parsed, out _);
            validated.Ui.LastSelectedDeviceSerial = null;
            Save(validated);
            return validated;
        }
        catch (JsonException ex)
        {
            throw new DexXException(DexXErrorCode.InvalidSettings, $"Invalid JSON in settings file: {ex.Message}", ex);
        }
    }

    private void SaveInternal(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        AtomicWrite(SettingsFilePath, json);
    }

    private static void AtomicWrite(string destinationPath, string content)
    {
        var tmp = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, destinationPath, overwrite: true);
    }
}
