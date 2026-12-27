using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using DexX.Core.Interfaces;
using DexX.Core.Models;

namespace DexX.Device.Processes;

/// <summary>
/// Tracks every long-running child process owned by DEX-X so exit/disconnect leaves zero orphans.
/// </summary>
public sealed class ProcessTracker : IDisposable
{
    private readonly ConcurrentDictionary<int, IProcessHandle> _active = new();
    private readonly ILoggerService? _logger;

    public ProcessTracker(ILoggerService? logger = null)
    {
        _logger = logger;
    }

    public int ActiveCount => _active.Count;

    public void Register(IProcessHandle handle)
    {
        _active[handle.ProcessId] = handle;
    }

    public void Unregister(int processId)
    {
        _active.TryRemove(processId, out _);
    }

    public void KillAllOwned()
    {
        foreach (var kv in _active.ToArray())
        {
            if (_active.TryRemove(kv.Key, out var handle))
            {
                try
                {
                    if (!handle.HasExited)
                    {
                        _logger?.Log(LogSeverity.Info, "Process", $"Terminating owned child process PID {kv.Key}.");
                        handle.KillTree();
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    _logger?.Log(LogSeverity.Debug, "Process", $"Process PID {kv.Key} already exited during cleanup.", exception: ex);
                }
                finally
                {
                    handle.Dispose();
                }
            }
        }
    }

    public void Dispose() => KillAllOwned();
}

internal sealed class ProcessHandleAdapter : IProcessHandle
{
    private readonly Process _process;
    private readonly Action<int>? _onDisposed;
    private bool _disposed;

    public ProcessHandleAdapter(Process process, Action<int>? onDisposed)
    {
        _process = process;
        _onDisposed = onDisposed;
    }

    public int ProcessId
    {
        get
        {
            try { return _process.Id; }
            catch (InvalidOperationException) { return -1; }
        }
    }

    public bool HasExited
    {
        get
        {
            try { return _process.HasExited; }
            catch (InvalidOperationException) { return true; }
        }
    }

    public Stream StandardInput => _process.StandardInput.BaseStream;
    public Stream StandardOutput => _process.StandardOutput.BaseStream;
    public Stream StandardError => _process.StandardError.BaseStream;

    public async Task<int> WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return _process.ExitCode;
    }

    public void KillTree()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var pid = ProcessId;
        try
        {
            if (!HasExited)
            {
                KillTree();
            }
        }
        finally
        {
            _process.Dispose();
            if (pid > 0)
            {
                _onDisposed?.Invoke(pid);
            }
        }
    }
}

/// <summary>
/// Safe external process runner using ArgumentList (never shell-string concatenation).
/// Handles timeouts, cancellation, spaces/non-ASCII paths, stdout/stderr capture, and cleanup.
/// </summary>
public sealed class SafeProcessRunner : IProcessRunner
{
    private readonly ProcessTracker _tracker;
    private readonly ILoggerService? _logger;

    public SafeProcessRunner(ProcessTracker tracker, ILoggerService? logger = null)
    {
        _tracker = tracker;
        _logger = logger;
    }

    public async Task<ProcessExecutionResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        string? workingDirectory = null)
    {
        var sw = Stopwatch.StartNew();
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var psi = CreateStartInfo(executablePath, arguments, redirectStdIn: false, redirectStdOut: true, redirectStdErr: true, workingDirectory);
        using var process = new Process { StartInfo = psi };

        var stdoutBuilder = new StringBuilder();
        var stderrBuilder = new StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (stdoutBuilder) { stdoutBuilder.AppendLine(e.Data); }
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (stderrBuilder) { stderrBuilder.AppendLine(e.Data); }
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{Path.GetFileName(executablePath)}'.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var timedOut = false;
        var cancelled = false;

        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
            }
            else
            {
                cancelled = true;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        sw.Stop();
        string stdout, stderr;
        lock (stdoutBuilder) { stdout = stdoutBuilder.ToString().TrimEnd(); }
        lock (stderrBuilder) { stderr = stderrBuilder.ToString().TrimEnd(); }

        return new ProcessExecutionResult(
            ExitCode: timedOut || cancelled ? -1 : process.ExitCode,
            StandardOutput: stdout,
            StandardError: stderr,
            TimedOut: timedOut,
            Cancelled: cancelled,
            Duration: sw.Elapsed);
    }

    public async Task<byte[]> RunForBytesAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(15);
        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var psi = CreateStartInfo(executablePath, arguments, redirectStdIn: false, redirectStdOut: true, redirectStdErr: true, null);
        using var process = new Process { StartInfo = psi };

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{Path.GetFileName(executablePath)}'.");
        }

        using var ms = new MemoryStream();
        var stderrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);
        var copyTask = process.StandardOutput.BaseStream.CopyToAsync(ms, linkedCts.Token);

        try
        {
            await Task.WhenAll(copyTask, stderrTask, process.WaitForExitAsync(linkedCts.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            var err = await stderrTask.ConfigureAwait(false);
            throw new DexXException(DexXErrorCode.ActionFailed, $"Command exited with code {process.ExitCode}: {err.Trim()}");
        }

        return ms.ToArray();
    }

    public IProcessHandle StartLongRunning(
        string executablePath,
        IReadOnlyList<string> arguments,
        bool redirectStandardInput = false,
        bool redirectStandardOutput = true,
        bool redirectStandardError = true,
        string? workingDirectory = null)
    {
        var psi = CreateStartInfo(executablePath, arguments, redirectStandardInput, redirectStandardOutput, redirectStandardError, workingDirectory);
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException($"Failed to start process '{Path.GetFileName(executablePath)}'.");
        }

        var handle = new ProcessHandleAdapter(process, _tracker.Unregister);
        _tracker.Register(handle);
        _logger?.Log(LogSeverity.Debug, "Process", $"Started owned process '{Path.GetFileName(executablePath)}' (PID {handle.ProcessId}).");
        return handle;
    }

    private static ProcessStartInfo CreateStartInfo(
        string executablePath,
        IReadOnlyList<string> arguments,
        bool redirectStdIn,
        bool redirectStdOut,
        bool redirectStdErr,
        string? workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = redirectStdIn,
            RedirectStandardOutput = redirectStdOut,
            RedirectStandardError = redirectStdErr
        };

        if (redirectStdOut)
        {
            psi.StandardOutputEncoding = Encoding.UTF8;
        }

        if (redirectStdErr)
        {
            psi.StandardErrorEncoding = Encoding.UTF8;
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }
}
