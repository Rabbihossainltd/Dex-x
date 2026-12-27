using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Validation;

namespace DexX.Diagnostics;

/// <summary>
/// Generates human-readable diagnostics text and sanitized ZIP support bundles (FR-160..FR-164).
/// Never includes ADB private keys, passwords, or personal file contents.
/// </summary>
public sealed class SupportBundleExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly ILoggerService _logger;

    public SupportBundleExporter(ILoggerService logger)
    {
        _logger = logger;
    }

    public static DiagnosticsSnapshot BuildBaseSnapshot(
        string connectionState,
        string adbStatus,
        string? adbPath,
        string? adbVersion,
        string? scrcpyServerPath,
        string? ffmpegPath,
        string? ffmpegVersion,
        AndroidDeviceInfo? device,
        EffectiveStreamConfig? effectiveStream,
        StreamStats? streamStats,
        string inputState,
        string? activeProfileName,
        IReadOnlyList<LogEntry> recentErrors,
        bool redactSerials = true)
    {
        var limitations = new List<string>();
        if (device is null)
        {
            limitations.Add("No authorized Android device is currently connected.");
        }
        else if (!device.Capabilities.AudioCaptureSupported)
        {
            limitations.Add($"Audio capture: {device.Capabilities.AudioSupportNote}");
        }

        limitations.Add("Relative mouse-look is best-effort via touch pan; not all Android games accept injected touch look identically.");
        limitations.Add("FPS and latency depend on phone hardware, USB cable/controller, codec, PC decoder, and game workload.");

        return new DiagnosticsSnapshot
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            AppVersion = typeof(SupportBundleExporter).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
            OperatingSystem = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            DotNetVersion = RuntimeInformation.FrameworkDescription,
            AdbStatus = adbStatus,
            AdbPath = adbPath,
            AdbVersion = adbVersion,
            ScrcpyServerPath = scrcpyServerPath,
            ScrcpyServerFound = !string.IsNullOrEmpty(scrcpyServerPath) && File.Exists(scrcpyServerPath),
            FfmpegPath = ffmpegPath,
            FfmpegVersion = ffmpegVersion,
            ConnectionState = connectionState,
            DeviceModel = device?.DisplayName,
            AndroidVersion = device is not null
                ? $"{device.AndroidVersion ?? "Unknown"} (API {device.ApiLevel?.ToString() ?? "?"})"
                : null,
            DeviceSerialDisplay = device is null
                ? null
                : (redactSerials ? device.ShortMaskedSerial : device.Serial),
            EffectiveStream = effectiveStream,
            StreamStats = streamStats,
            InputState = inputState,
            ActiveProfileName = activeProfileName,
            RecentErrors = recentErrors,
            KnownLimitations = limitations
        };
    }

    public string FormatSnapshotText(
        DiagnosticsSnapshot snapshot,
        bool redactUserPaths = true,
        bool redactSerials = true,
        IEnumerable<string>? knownSerials = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== DEX-X Diagnostics Report ===");
        sb.AppendLine($"Generated (UTC): {snapshot.GeneratedAt:O}");
        sb.AppendLine($"App Version:     {snapshot.AppVersion}");
        sb.AppendLine($"OS:              {snapshot.OperatingSystem} ({snapshot.Architecture})");
        sb.AppendLine($".NET Runtime:    {snapshot.DotNetVersion}");
        sb.AppendLine();
        sb.AppendLine("--- Tools ---");
        sb.AppendLine($"ADB Status:      {snapshot.AdbStatus}");
        sb.AppendLine($"ADB Path:        {snapshot.AdbPath ?? "Not found"}");
        sb.AppendLine($"ADB Version:     {snapshot.AdbVersion ?? "Unavailable"}");
        sb.AppendLine($"scrcpy-server:   {(snapshot.ScrcpyServerFound ? snapshot.ScrcpyServerPath : "Not found")}");
        sb.AppendLine($"FFmpeg Path:     {snapshot.FfmpegPath ?? "Not found"}");
        sb.AppendLine($"FFmpeg Version:  {snapshot.FfmpegVersion ?? "Unavailable"}");
        sb.AppendLine();
        sb.AppendLine("--- Device & Session ---");
        sb.AppendLine($"State:           {snapshot.ConnectionState}");
        sb.AppendLine($"Device Model:    {snapshot.DeviceModel ?? "None"}");
        sb.AppendLine($"Android Version: {snapshot.AndroidVersion ?? "None"}");
        sb.AppendLine($"Serial:          {snapshot.DeviceSerialDisplay ?? "None"}");
        sb.AppendLine($"Input State:     {snapshot.InputState}");
        sb.AppendLine($"Active Profile:  {snapshot.ActiveProfileName ?? "None"}");

        if (snapshot.EffectiveStream is not null)
        {
            var es = snapshot.EffectiveStream;
            sb.AppendLine();
            sb.AppendLine("--- Effective Stream Configuration ---");
            sb.AppendLine($"Codec:           {es.VideoCodec}");
            sb.AppendLine($"Resolution:      {es.VideoWidth}x{es.VideoHeight} (requested max {es.RequestedMaxSize})");
            sb.AppendLine($"Bitrate Req:     {es.RequestedBitRateBps / 1000} kbps");
            sb.AppendLine($"Max FPS Req:     {es.RequestedMaxFps}");
            sb.AppendLine($"Decoder:         {es.EffectiveDecoder} (HW={es.IsHardwareDecoding})");
            sb.AppendLine($"Audio:           {es.AudioStatus} (Active={es.AudioActive}, Codec={es.AudioCodec ?? "none"})");
            sb.AppendLine($"Control Channel: {(es.ControlActive ? "Active" : "Inactive")}");
        }

        if (snapshot.StreamStats is not null)
        {
            var st = snapshot.StreamStats;
            sb.AppendLine();
            sb.AppendLine("--- Measured Stream Stats ---");
            sb.AppendLine($"Measured FPS:    {st.FormattedFps}");
            sb.AppendLine($"Frames Recv/Dec: {st.FramesReceived} / {st.FramesDecoded}");
            sb.AppendLine($"Dropped Frames:  {st.FramesDropped}");
            sb.AppendLine($"Corrupt Packets: {st.CorruptPackets}");
            sb.AppendLine($"Bitrate:         {st.FormattedBitrate}");
            sb.AppendLine($"Pipeline Lat:    {st.FormattedLatency}");
        }

        if (snapshot.RecentErrors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Recent Warnings/Errors ---");
            foreach (var err in snapshot.RecentErrors.TakeLast(20))
            {
                sb.AppendLine(err.ToFormattedLine());
            }
        }

        if (snapshot.KnownLimitations.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Known Limitations ---");
            foreach (var lim in snapshot.KnownLimitations)
            {
                sb.AppendLine($"- {lim}");
            }
        }

        return PathAndPackageValidator.SanitizeTextForExport(sb.ToString(), redactUserPaths, redactSerials, knownSerials);
    }

    public string ExportSupportBundle(
        string outputZipPath,
        DiagnosticsSnapshot snapshot,
        bool redactUserPaths = true,
        bool redactSerials = true,
        IEnumerable<string>? knownSerials = null)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath))
        {
            throw new DexXException(DexXErrorCode.InvalidPath, "Support bundle output path cannot be empty.");
        }

        var dir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{outputZipPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var archive = ZipFile.Open(tmpPath, ZipArchiveMode.Create))
            {
                var summaryText = FormatSnapshotText(snapshot, redactUserPaths, redactSerials, knownSerials);
                WriteTextEntry(archive, "diagnostics.txt", summaryText);

                var jsonText = PathAndPackageValidator.SanitizeTextForExport(
                    JsonSerializer.Serialize(snapshot, JsonOptions),
                    redactUserPaths,
                    redactSerials,
                    knownSerials);
                WriteTextEntry(archive, "diagnostics.json", jsonText);

                var recentLines = _logger.GetRecentEntries(1000)
                    .Select(e => e.ToFormattedLine());
                var recentLog = PathAndPackageValidator.SanitizeTextForExport(
                    string.Join(Environment.NewLine, recentLines),
                    redactUserPaths,
                    redactSerials,
                    knownSerials);
                WriteTextEntry(archive, "logs/recent-session.log", recentLog);

                WriteTextEntry(archive, "PRIVACY_NOTICE.txt",
                    "This support bundle was generated locally by DEX-X.\n" +
                    $"User paths redacted: {redactUserPaths}\n" +
                    $"Device serials redacted: {redactSerials}\n" +
                    "No ADB private keys, passwords, clipboard contents, or personal phone files are included.\n");
            }

            File.Move(tmpPath, outputZipPath, overwrite: true);
            _logger.Log(LogSeverity.Info, "Diagnostics", $"Support bundle exported to {Path.GetFileName(outputZipPath)}.");
            return outputZipPath;
        }
        catch
        {
            if (File.Exists(tmpPath))
            {
                File.Delete(tmpPath);
            }

            throw;
        }
    }

    private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}
