using System.Diagnostics;
using System.Text.RegularExpressions;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Validation;
using DexX.Device.Adb;
using DexX.Device.Discovery;

namespace DexX.Transfer;

/// <summary>
/// User-initiated PC-to-phone and phone-to-PC file transfers via ADB with conflict checking,
/// real progress/speed parsing, safe cancellation, and zero silent overwrites (FR-120..FR-125).
/// </summary>
public sealed partial class FileTransferService : IFileTransferService
{
    [GeneratedRegex(@"\[\s*(\d+)%\]", RegexOptions.Compiled)]
    private static partial Regex AdbProgressPercentRegex();

    private readonly IAdbClient _adbClient;
    private readonly Func<string?> _customAdbPathProvider;
    private readonly IProcessRunner? _processRunner;
    private readonly ILoggerService? _logger;

    public FileTransferService(
        IAdbClient adbClient,
        Func<string?> customAdbPathProvider,
        ILoggerService? logger = null,
        IProcessRunner? processRunner = null)
    {
        _adbClient = adbClient;
        _customAdbPathProvider = customAdbPathProvider;
        _logger = logger;
        _processRunner = processRunner;
    }

    public async Task<TransferProgress> TransferAsync(
        TransferRequest request,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var adb = ToolLocator.FindAdb(_customAdbPathProvider()) ?? _adbClient.ResolvedAdbPath;
        if (string.IsNullOrEmpty(adb))
        {
            return Fail(request, DexXErrorCode.AdbMissing, ErrorCatalog.Get(DexXErrorCode.AdbMissing).Explanation, progress);
        }

        if (!PathAndPackageValidator.IsValidSerial(request.Serial))
        {
            return Fail(request, DexXErrorCode.InvalidPath, "Invalid device serial.", progress);
        }

        return request.Direction == TransferDirection.PcToPhone
            ? await TransferPcToPhoneAsync(adb, request, progress, cancellationToken).ConfigureAwait(false)
            : await TransferPhoneToPcAsync(adb, request, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TransferProgress> TransferPcToPhoneAsync(
        string adb,
        TransferRequest request,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(request.SourcePath))
        {
            return Fail(request, DexXErrorCode.InvalidPath, $"Source file does not exist: {request.SourcePath}", progress);
        }

        var fileName = PathAndPackageValidator.SanitizeFileName(Path.GetFileName(request.SourcePath));
        var remoteDest = request.DestinationPath.EndsWith('/')
            ? PathAndPackageValidator.CombineAndroidPath(request.DestinationPath, fileName)
            : request.DestinationPath;

        if (!PathAndPackageValidator.IsValidAndroidPath(remoteDest))
        {
            return Fail(request, DexXErrorCode.InvalidPath, $"Invalid Android destination path: '{remoteDest}'.", progress);
        }

        // Conflict handling — never silently overwrite (FR-124).
        var exists = await _adbClient.RemotePathExistsAsync(request.Serial, remoteDest, cancellationToken).ConfigureAwait(false);
        if (exists)
        {
            switch (request.ConflictPolicy)
            {
                case TransferConflictPolicy.Skip:
                    return Report(new TransferProgress
                    {
                        TransferId = request.Id,
                        Direction = request.Direction,
                        SourcePath = request.SourcePath,
                        DestinationPath = remoteDest,
                        Status = TransferStatus.Cancelled,
                        Message = "Skipped because destination file already exists."
                    }, progress);
                case TransferConflictPolicy.Ask:
                    return Fail(request, DexXErrorCode.FileConflict,
                        $"Destination '{remoteDest}' already exists on the phone. Choose Rename or Overwrite to proceed.", progress);
                case TransferConflictPolicy.Rename:
                    remoteDest = BuildUniqueRemoteName(remoteDest);
                    break;
                case TransferConflictPolicy.Overwrite:
                    break;
            }
        }

        var totalBytes = new FileInfo(request.SourcePath).Length;
        var sw = Stopwatch.StartNew();

        var result = await RunAdbTransferProcessAsync(
            adb,
            new[] { "-s", request.Serial, "push", "-p", request.SourcePath, remoteDest },
            request,
            remoteDest,
            totalBytes,
            sw,
            progress,
            cancellationToken).ConfigureAwait(false);

        // Never delete a pre-existing remote file when an overwrite transfer fails/cancels (data-loss prevention).
        if ((result.Status == TransferStatus.Cancelled || result.Status == TransferStatus.Failed) &&
            (!exists || request.ConflictPolicy == TransferConflictPolicy.Rename))
        {
            await _adbClient.RemoveRemoteFileAsync(request.Serial, remoteDest, CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<TransferProgress> TransferPhoneToPcAsync(
        string adb,
        TransferRequest request,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!PathAndPackageValidator.IsValidAndroidPath(request.SourcePath))
        {
            return Fail(request, DexXErrorCode.InvalidPath, $"Invalid Android source path: '{request.SourcePath}'.", progress);
        }

        var fileName = PathAndPackageValidator.SanitizeFileName(Path.GetFileName(request.SourcePath.Replace('\\', '/')));
        var localDest = Directory.Exists(request.DestinationPath)
            ? Path.Combine(request.DestinationPath, fileName)
            : request.DestinationPath;

        var destDir = Path.GetDirectoryName(localDest);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        if (File.Exists(localDest))
        {
            switch (request.ConflictPolicy)
            {
                case TransferConflictPolicy.Skip:
                    return Report(new TransferProgress
                    {
                        TransferId = request.Id,
                        Direction = request.Direction,
                        SourcePath = request.SourcePath,
                        DestinationPath = localDest,
                        Status = TransferStatus.Cancelled,
                        Message = "Skipped because local file already exists."
                    }, progress);
                case TransferConflictPolicy.Ask:
                    return Fail(request, DexXErrorCode.FileConflict,
                        $"Destination '{localDest}' already exists. Choose Rename or Overwrite to proceed.", progress);
                case TransferConflictPolicy.Rename:
                    localDest = PathAndPackageValidator.ResolveUniqueLocalPath(localDest);
                    break;
                case TransferConflictPolicy.Overwrite:
                    break;
            }
        }

        // Pull to temporary partial file and rename atomically on completion (FR-123).
        var tempDest = $"{localDest}.{Guid.NewGuid():N}.dexx-partial";
        var sw = Stopwatch.StartNew();

        var result = await RunAdbTransferProcessAsync(
            adb,
            new[] { "-s", request.Serial, "pull", "-p", request.SourcePath, tempDest },
            request,
            localDest,
            null,
            sw,
            progress,
            cancellationToken).ConfigureAwait(false);

        if (result.Status == TransferStatus.Completed && File.Exists(tempDest))
        {
            var actualSize = new FileInfo(tempDest).Length;
            File.Move(tempDest, localDest, overwrite: request.ConflictPolicy == TransferConflictPolicy.Overwrite);
            return Report(result with { BytesTransferred = actualSize, TotalBytes = actualSize, PercentComplete = 100 }, progress);
        }

        if (File.Exists(tempDest))
        {
            try { File.Delete(tempDest); } catch (IOException) { }
        }

        return result;
    }

    private async Task<TransferProgress> RunAdbTransferProcessAsync(
        string adb,
        IReadOnlyList<string> args,
        TransferRequest request,
        string displayDestination,
        long? totalBytes,
        Stopwatch sw,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = adb,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        Report(new TransferProgress
        {
            TransferId = request.Id,
            Direction = request.Direction,
            SourcePath = request.SourcePath,
            DestinationPath = displayDestination,
            Status = TransferStatus.InProgress,
            PercentComplete = 0,
            TotalBytes = totalBytes,
            Message = "Starting transfer..."
        }, progress);

        var stderrLines = new List<string>();
        var lastPercent = 0;

        void HandleProgressText(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            var match = AdbProgressPercentRegex().Match(line);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var pct))
            {
                lastPercent = Math.Clamp(pct, 0, 100);
                var transferred = totalBytes.HasValue ? (totalBytes.Value * lastPercent) / 100 : 0;
                var speed = sw.Elapsed.TotalSeconds > 0.1 && transferred > 0 ? transferred / sw.Elapsed.TotalSeconds : (double?)null;
                Report(new TransferProgress
                {
                    TransferId = request.Id,
                    Direction = request.Direction,
                    SourcePath = request.SourcePath,
                    DestinationPath = displayDestination,
                    Status = TransferStatus.InProgress,
                    PercentComplete = lastPercent,
                    BytesTransferred = transferred,
                    TotalBytes = totalBytes,
                    SpeedBytesPerSecond = speed,
                    Message = $"Transferring ({lastPercent}%)..."
                }, progress);
            }
        }

        if (_processRunner is not null)
        {
            using var handle = _processRunner.StartLongRunning(adb, args, redirectStandardInput: false, redirectStandardOutput: true, redirectStandardError: true);
            try
            {
                var stdoutTask = ReadProgressStreamAsync(handle.StandardOutput, null, HandleProgressText, ct);
                var stderrTask = ReadProgressStreamAsync(handle.StandardError, stderrLines, HandleProgressText, ct);
                var exitCode = await handle.WaitForExitAsync(ct).ConfigureAwait(false);
                await Task.WhenAny(Task.WhenAll(stdoutTask, stderrTask), Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
                return FinalizeTransfer(exitCode, stderrLines, request, displayDestination, totalBytes, sw, progress);
            }
            catch (OperationCanceledException)
            {
                handle.KillTree();
                _logger?.Log(LogSeverity.Info, "Transfer", $"File transfer cancelled by user: {Path.GetFileName(request.SourcePath)}");
                return Report(new TransferProgress
                {
                    TransferId = request.Id,
                    Direction = request.Direction,
                    SourcePath = request.SourcePath,
                    DestinationPath = displayDestination,
                    Status = TransferStatus.Cancelled,
                    ErrorCode = DexXErrorCode.FileTransferCancelled,
                    Message = "Transfer cancelled and partial file cleaned up."
                }, progress);
            }
            catch (Exception ex)
            {
                handle.KillTree();
                _logger?.Log(LogSeverity.Error, "Transfer", "File transfer failed.", exception: ex);
                return Fail(request, DexXErrorCode.ActionFailed, ex.Message, progress);
            }
        }

        using var process = new Process { StartInfo = psi };

        process.OutputDataReceived += (_, e) => HandleProgressText(e.Data);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (stderrLines) { stderrLines.Add(e.Data); }
                HandleProgressText(e.Data);
            }
        };

        try
        {
            if (!process.Start())
            {
                return Fail(request, DexXErrorCode.ActionFailed, "Could not start ADB transfer process.", progress);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            _logger?.Log(LogSeverity.Info, "Transfer", $"File transfer cancelled by user: {Path.GetFileName(request.SourcePath)}");
            return Report(new TransferProgress
            {
                TransferId = request.Id,
                Direction = request.Direction,
                SourcePath = request.SourcePath,
                DestinationPath = displayDestination,
                Status = TransferStatus.Cancelled,
                ErrorCode = DexXErrorCode.FileTransferCancelled,
                Message = "Transfer cancelled and partial file cleaned up."
            }, progress);
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Error, "Transfer", "File transfer failed.", exception: ex);
            return Fail(request, DexXErrorCode.ActionFailed, ex.Message, progress);
        }

        return FinalizeTransfer(process.ExitCode, stderrLines, request, displayDestination, totalBytes, sw, progress);
    }

    private static async Task ReadProgressStreamAsync(Stream stream, List<string>? collectLines, Action<string?> onLine, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(stream);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (collectLines is not null)
                {
                    lock (collectLines) { collectLines.Add(line); }
                }

                onLine(line);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private TransferProgress FinalizeTransfer(
        int exitCode,
        List<string> stderrLines,
        TransferRequest request,
        string displayDestination,
        long? totalBytes,
        Stopwatch sw,
        IProgress<TransferProgress>? progress)
    {
        string stderr;
        lock (stderrLines) { stderr = string.Join(Environment.NewLine, stderrLines).Trim(); }

        if (exitCode != 0)
        {
            var code = AdbOutputParser.ClassifyAdbError(stderr, string.Empty);
            _logger?.Log(LogSeverity.Error, "Transfer", $"Transfer failed ({code}).", stderr);
            return Fail(request, code, string.IsNullOrEmpty(stderr) ? ErrorCatalog.Get(code).Explanation : stderr, progress);
        }

        var speedFinal = sw.Elapsed.TotalSeconds > 0.05 && totalBytes.HasValue
            ? totalBytes.Value / sw.Elapsed.TotalSeconds
            : (double?)null;

        _logger?.Log(LogSeverity.Info, "Transfer", $"Transfer completed: {Path.GetFileName(request.SourcePath)} -> {displayDestination}");
        return Report(new TransferProgress
        {
            TransferId = request.Id,
            Direction = request.Direction,
            SourcePath = request.SourcePath,
            DestinationPath = displayDestination,
            Status = TransferStatus.Completed,
            PercentComplete = 100,
            BytesTransferred = totalBytes ?? 0,
            TotalBytes = totalBytes,
            SpeedBytesPerSecond = speedFinal,
            Message = "Transfer completed."
        }, progress);
    }

    private static string BuildUniqueRemoteName(string remotePath)
    {
        var dir = Path.GetDirectoryName(remotePath.Replace('/', Path.DirectorySeparatorChar))?.Replace(Path.DirectorySeparatorChar, '/') ?? "/";
        var stem = Path.GetFileNameWithoutExtension(remotePath);
        var ext = Path.GetExtension(remotePath);
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        return PathAndPackageValidator.CombineAndroidPath(dir, $"{stem}_{stamp}{ext}");
    }

    private static TransferProgress Fail(TransferRequest req, DexXErrorCode code, string message, IProgress<TransferProgress>? progress) =>
        Report(new TransferProgress
        {
            TransferId = req.Id,
            Direction = req.Direction,
            SourcePath = req.SourcePath,
            DestinationPath = req.DestinationPath,
            Status = TransferStatus.Failed,
            ErrorCode = code,
            Message = message
        }, progress);

    private static TransferProgress Report(TransferProgress p, IProgress<TransferProgress>? progress)
    {
        progress?.Report(p);
        return p;
    }
}
