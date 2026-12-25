namespace DualSync.Core;

public sealed record AudioRoutingProfileOutput(
    string EndpointId,
    AudioOutputSettings Settings);

public sealed record AudioRoutingProfile(
    Guid Id,
    string Name,
    IReadOnlyList<AudioRoutingProfileOutput> Outputs,
    DateTimeOffset UpdatedAtUtc);
