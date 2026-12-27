using System.Collections.Concurrent;
using System.Text;
using DexX.Core.Interfaces;
using DexX.Core.Models;

namespace DexX.Diagnostics;

/// <summary>
/// Thread-safe structured rotating file logger with bounded in-memory ring buffer.
/// Never throws on log I/O failure so logging cannot crash the host application.
/// </summary>
public sealed class RotatingFileLogger : ILoggerService, IDisposable
{
    private const long DefaultMaxFileBytes = 5 * 1024 * 1024; // 5 MiB per file
    private const int DefaultMaxRetainedFiles = 5;
    private const int MaxMemoryEntries = 1000;

    private readonly object _fileLock = new();
    private readonly long _maxFileBytes;
    private readonly int _maxRetainedFiles;
    private readonly ConcurrentQueue<LogEntry> _recentEntries = new();
    private readonly ConcurrentQueue<LogEntry> _recentErrors = new();
    private int _memoryCount;
    private int _errorCount;
    private StreamWriter? _writer;
    private string _currentLogPath = string.Empty;
    private bool _disposed;

    public string LogDirectory { get; }
    public event EventHandler<LogEntry>? EntryLogged;

    public RotatingFileLogger(
        string logDirectory,
        long maxFileBytes = DefaultMaxFileBytes,
        int maxRetainedFiles = DefaultMaxRetainedFiles)
    {
        LogDirectory = logDirectory;
        _maxFileBytes = Math.Max(64 * 1024, maxFileBytes);
        _maxRetainedFiles = Math.Max(2, maxRetainedFiles);
        Directory.CreateDirectory(LogDirectory);
        OpenNewOrExistingWriter();
    }

    public void Log(LogSeverity severity, string category, string message, string? details = null, Exception? exception = null)
    {
        var mergedDetails = details;
        if (exception is not null)
        {
            var exText = $"{exception.GetType().Name}: {exception.Message}";
            mergedDetails = string.IsNullOrEmpty(mergedDetails) ? exText : $"{mergedDetails} | {exText}";
        }

        var entry = new LogEntry(DateTimeOffset.UtcNow, severity, category, message, mergedDetails);

        _recentEntries.Enqueue(entry);
        if (Interlocked.Increment(ref _memoryCount) > MaxMemoryEntries)
        {
            if (_recentEntries.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _memoryCount);
            }
        }

        if (severity >= LogSeverity.Warning)
        {
            _recentErrors.Enqueue(entry);
            if (Interlocked.Increment(ref _errorCount) > 200)
            {
                if (_recentErrors.TryDequeue(out _))
                {
                    Interlocked.Decrement(ref _errorCount);
                }
            }
        }

        WriteToFile(entry);
        var handlers = EntryLogged;
        if (handlers is not null)
        {
            foreach (EventHandler<LogEntry> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this, entry);
                }
                catch
                {
                    // Logging must never crash or abort caller workflows (e.g., stream startup / error transitions).
                }
            }
        }
    }

    public IReadOnlyList<LogEntry> GetRecentEntries(int maxCount = 200)
    {
        var snapshot = _recentEntries.ToArray();
        return snapshot.Length <= maxCount ? snapshot : snapshot[^maxCount..];
    }

    public IReadOnlyList<LogEntry> GetRecentErrors(int maxCount = 50)
    {
        var snapshot = _recentErrors.ToArray();
        return snapshot.Length <= maxCount ? snapshot : snapshot[^maxCount..];
    }

    public IReadOnlyList<string> GetLogFiles()
    {
        if (!Directory.Exists(LogDirectory))
        {
            return Array.Empty<string>();
        }

        return Directory.GetFiles(LogDirectory, "dex-x*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
    }

    private void WriteToFile(LogEntry entry)
    {
        lock (_fileLock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (_writer is null)
                {
                    OpenNewOrExistingWriter();
                }

                if (_writer is null)
                {
                    return;
                }

                if (new FileInfo(_currentLogPath).Exists && new FileInfo(_currentLogPath).Length >= _maxFileBytes)
                {
                    Rotate();
                }

                _writer.WriteLine(entry.ToFormattedLine());
                _writer.Flush();
            }
            catch (IOException)
            {
                // Avoid recursive crash during disk-full or locked file condition.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void OpenNewOrExistingWriter()
    {
        _currentLogPath = Path.Combine(LogDirectory, $"dex-x-{DateTime.UtcNow:yyyyMMdd}.log");
        var stream = new FileStream(_currentLogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void Rotate()
    {
        _writer?.Dispose();
        _writer = null;

        var archivedName = $"dex-x-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.log";
        var archivedPath = Path.Combine(LogDirectory, archivedName);
        if (File.Exists(_currentLogPath))
        {
            File.Move(_currentLogPath, archivedPath, overwrite: true);
        }

        var files = Directory.GetFiles(LogDirectory, "dex-x*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        for (var i = _maxRetainedFiles; i < files.Count; i++)
        {
            try
            {
                File.Delete(files[i]);
            }
            catch (IOException)
            {
            }
        }

        OpenNewOrExistingWriter();
    }

    public void Dispose()
    {
        lock (_fileLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}
