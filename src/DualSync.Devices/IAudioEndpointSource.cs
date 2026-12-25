using DualSync.Core;

namespace DualSync.Devices;

/// <summary>Platform adapter for render endpoint enumeration.</summary>
public interface IAudioEndpointSource
{
    IReadOnlyList<AudioEndpointDescriptor> EnumerateRenderEndpoints();
}
