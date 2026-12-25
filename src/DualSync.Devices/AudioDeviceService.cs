using DualSync.Core;

namespace DualSync.Devices;

/// <summary>
/// Provides asynchronous endpoint snapshots and forwards lifecycle changes from the platform adapter.
/// </summary>
public sealed class AudioDeviceService : IAsyncDisposable
{
    private readonly IAudioEndpointSource _source;
    private readonly IAudioEndpointMonitor _monitor;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;
    private int _disposed;

    public AudioDeviceService(IAudioEndpointSource source, IAudioEndpointMonitor monitor)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _monitor.EndpointChanged += OnEndpointChanged;
    }

    /// <summary>Raised on a background thread. UI consumers must dispatch to their UI thread.</summary>
    public event EventHandler<AudioEndpointChange>? EndpointChanged;

    public Task<IReadOnlyList<AudioEndpointDescriptor>> EnumerateRenderEndpointsAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return Task.Run(_source.EnumerateRenderEndpoints, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _monitor.EndpointChanged -= OnEndpointChanged;
        await _monitor.DisposeAsync().ConfigureAwait(false);
    }

    private void OnEndpointChanged(object? sender, AudioEndpointChange change) =>
        EndpointChanged?.Invoke(this, change);
}
