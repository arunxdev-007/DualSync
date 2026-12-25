namespace DualSync.Core;

public enum AudioEndpointState
{
    Unknown,
    Active,
    Disabled,
    NotPresent,
    Unplugged
}

public enum AudioEndpointTransport
{
    Unknown,
    Bluetooth
}

public enum AudioEndpointFlow
{
    Unknown,
    Render,
    Capture,
    All
}

public enum AudioEndpointChangeKind
{
    Added,
    Removed,
    StateChanged,
    DefaultChanged,
    PropertiesChanged
}

/// <summary>
/// Platform-neutral view of an audio endpoint. Endpoint IDs are opaque identifiers.
/// </summary>
public sealed record AudioEndpointDescriptor(
    string Id,
    string Name,
    string? PlatformInstanceId,
    AudioEndpointState State,
    AudioEndpointTransport Transport,
    bool IsDefault)
{
    public bool CanSelectAsAdditionalOutput => State == AudioEndpointState.Active && !IsDefault;
}

/// <summary>
/// Lightweight notification raised after a Windows endpoint change callback has been queued
/// and dispatched away from the Core Audio callback thread.
/// </summary>
public sealed record AudioEndpointChange(
    AudioEndpointChangeKind Kind,
    string? EndpointId,
    AudioEndpointState? State = null,
    AudioEndpointFlow Flow = AudioEndpointFlow.Unknown);
