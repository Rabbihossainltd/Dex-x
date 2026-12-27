namespace DexX.Core.Models;

public enum LogSeverity
{
    Debug,
    Info,
    Warning,
    Error,
    Critical
}

public sealed record LogEntry(
    DateTimeOffset Timestamp,
    LogSeverity Severity,
    string Category,
    string Message,
    string? Details = null)
{
    public string ToFormattedLine()
    {
        var baseLine = $"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{Severity.ToString().ToUpperInvariant(),-8}] [{Category}] {Message}";
        return string.IsNullOrEmpty(Details) ? baseLine : $"{baseLine} | {Details}";
    }
}

public sealed record DiagnosticsSnapshot
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; init; } = "1.0.0";
    public string OperatingSystem { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
    public string DotNetVersion { get; init; } = string.Empty;
    public string AdbStatus { get; init; } = "Not checked";
    public string? AdbPath { get; init; }
    public string? AdbVersion { get; init; }
    public string? ScrcpyServerPath { get; init; }
    public bool ScrcpyServerFound { get; init; }
    public string? FfmpegPath { get; init; }
    public string? FfmpegVersion { get; init; }
    public string ConnectionState { get; init; } = "AdbUnavailable";
    public string? DeviceModel { get; init; }
    public string? AndroidVersion { get; init; }
    public string? DeviceSerialDisplay { get; init; }
    public EffectiveStreamConfig? EffectiveStream { get; init; }
    public StreamStats? StreamStats { get; init; }
    public string InputState { get; init; } = "Idle";
    public string? ActiveProfileName { get; init; }
    public IReadOnlyList<LogEntry> RecentErrors { get; init; } = Array.Empty<LogEntry>();
    public IReadOnlyList<string> KnownLimitations { get; init; } = Array.Empty<string>();
}
