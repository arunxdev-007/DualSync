using System.Collections.Concurrent;
using System.Threading.Channels;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DualSync.Infrastructure;

/// <summary>Writes structured log records through a bounded background queue.</summary>
public sealed class JsonLinesFileLoggerProvider : ILoggerProvider
{
    private const int QueueCapacity = 2048;
    private const int RecentCapacity = 300;
    private readonly Channel<LogRecord> _queue = Channel.CreateBounded<LogRecord>(new BoundedChannelOptions(QueueCapacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false
    });
    private readonly ConcurrentQueue<LogRecord> _recent = new();
    private readonly string _filePath;
    private readonly Task _writerTask;
    private long _droppedRecords;
    private int _disposed;

    public JsonLinesFileLoggerProvider(string? logDirectory = null)
    {
        logDirectory ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DualSync",
            "Logs");
        Directory.CreateDirectory(logDirectory);
        _filePath = Path.Combine(logDirectory, $"dualsync-{DateTime.UtcNow:yyyyMMdd}.jsonl");
        _writerTask = Task.Run(WriteLoopAsync);
    }

    public long DroppedRecords => Interlocked.Read(ref _droppedRecords);

    public IReadOnlyList<string> RecentEntries => _recent
        .ToArray()
        .Select(record => $"{record.TimestampUtc.LocalDateTime:T} {record.Level,-11} {record.Category}: {record.Message}")
        .ToArray();

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _queue.Writer.TryComplete();
        _writerTask.GetAwaiter().GetResult();
    }

    private bool TryWrite(LogRecord record)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        if (!_queue.Writer.TryWrite(record))
        {
            Interlocked.Increment(ref _droppedRecords);
            return false;
        }

        _recent.Enqueue(record);
        while (_recent.Count > RecentCapacity)
        {
            _recent.TryDequeue(out _);
        }

        return true;
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await using var stream = new FileStream(
                _filePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.ReadWrite,
                16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var writer = new StreamWriter(stream);
            await foreach (var record in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    var json = JsonSerializer.Serialize(record);
                    await writer.WriteLineAsync(json).ConfigureAwait(false);
                    await writer.FlushAsync().ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    System.Diagnostics.Trace.TraceError("DualSync could not write a log entry: {0}", exception);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError("DualSync could not open its log file: {0}", exception);
            while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out _))
                {
                    // Drain records after a persistent file failure so producers stay bounded.
                }
            }
        }
    }

    private sealed class FileLogger(JsonLinesFileLoggerProvider provider, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.Where(pair => pair.Key != "{OriginalFormat}")
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
                : new Dictionary<string, object?>(StringComparer.Ordinal);
            provider.TryWrite(new LogRecord(
                DateTimeOffset.UtcNow,
                logLevel.ToString(),
                categoryName,
                eventId.Id,
                formatter(state, exception),
                properties,
                exception?.ToString()));
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }

    private sealed record LogRecord(
        DateTimeOffset TimestampUtc,
        string Level,
        string Category,
        int EventId,
        string Message,
        IReadOnlyDictionary<string, object?> Properties,
        string? Exception);
}
