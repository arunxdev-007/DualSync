using DualSync.Core;

namespace DualSync.Devices;

public interface IAudioEndpointMonitor : IAsyncDisposable
{
    event EventHandler<AudioEndpointChange>? EndpointChanged;
}
