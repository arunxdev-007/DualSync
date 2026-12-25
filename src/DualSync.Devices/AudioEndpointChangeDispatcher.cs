using System.Diagnostics;
using System.Threading.Channels;
using DualSync.Core;

namespace DualSync.Devices;

/// <summary>
/// Queues endpoint notifications and invokes subscribers asynchronously away from the publishing
/// thread. The publisher never waits for subscribers to finish.
/// </summary>
public sealed class AudioEndpointChangeDispatcher : IAsyncDisposable
{
    private readonly Channel<AudioEndpointChange> _changes = Channel.CreateUnbounded<AudioEndpointChange>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    private readonly Task _dispatchTask;
    private int _disposed;

    public AudioEndpointChangeDispatcher()
    {
        _dispatchTask = Task.Run(DispatchChangesAsync);
    }

    public event EventHandler<AudioEndpointChange>? EndpointChanged;

    /// <summary>Queues one endpoint notification. Returns false after disposal.</summary>
    public bool TryPublish(AudioEndpointChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return Volatile.Read(ref _disposed) == 0 && _changes.Writer.TryWrite(change);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            await _dispatchTask.ConfigureAwait(false);
            return;
        }

        _changes.Writer.TryComplete();
        await _dispatchTask.ConfigureAwait(false);
    }

    private async Task DispatchChangesAsync()
    {
        await foreach (var change in _changes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var subscribers = EndpointChanged;
            if (subscribers is null)
            {
                continue;
            }

            foreach (EventHandler<AudioEndpointChange> subscriber in subscribers.GetInvocationList())
            {
                try
                {
                    subscriber(this, change);
                }
                catch (Exception exception)
                {
                    Trace.TraceError("Audio endpoint notification subscriber failed: {0}", exception);
                }
            }
        }
    }
}
