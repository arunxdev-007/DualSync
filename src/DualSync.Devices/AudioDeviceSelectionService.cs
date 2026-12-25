using DualSync.Core;

namespace DualSync.Devices;

public sealed class AudioDeviceSelectionChangedEventArgs : EventArgs
{
    public AudioDeviceSelectionChangedEventArgs(IReadOnlyList<string> endpointIds)
    {
        EndpointIds = endpointIds;
    }

    public IReadOnlyList<string> EndpointIds { get; }
}

/// <summary>
/// Validates selected additional render endpoints against a fresh endpoint snapshot. The current
/// default render endpoint is excluded so loopback capture cannot be routed back into its source.
/// </summary>
public sealed class AudioDeviceSelectionService
{
    private readonly IAudioEndpointSource _source;
    private readonly object _gate = new();
    private string[] _selectedEndpointIds = [];

    public AudioDeviceSelectionService(IAudioEndpointSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public event EventHandler<AudioDeviceSelectionChangedEventArgs>? SelectionChanged;

    public IReadOnlyList<string> SelectedEndpointIds
    {
        get
        {
            lock (_gate)
            {
                return Array.AsReadOnly((string[])_selectedEndpointIds.Clone());
            }
        }
    }

    public bool TrySetSelection(IEnumerable<string> endpointIds, out string? error)
    {
        ArgumentNullException.ThrowIfNull(endpointIds);

        var requestedIds = endpointIds.ToArray();
        if (requestedIds.Any(string.IsNullOrWhiteSpace))
        {
            error = "Endpoint IDs must not be empty.";
            return false;
        }

        if (requestedIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != requestedIds.Length)
        {
            error = "An endpoint can only be selected once.";
            return false;
        }

        var endpoints = _source.EnumerateRenderEndpoints();
        var byId = endpoints.ToDictionary(endpoint => endpoint.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var endpointId in requestedIds)
        {
            if (!byId.TryGetValue(endpointId, out var endpoint))
            {
                error = $"The selected endpoint '{endpointId}' is no longer available.";
                return false;
            }

            if (endpoint.State != AudioEndpointState.Active)
            {
                error = $"The selected endpoint '{endpoint.Name}' is not active.";
                return false;
            }

            if (endpoint.IsDefault)
            {
                error = $"The default render endpoint '{endpoint.Name}' is reserved for normal system playback and loopback capture.";
                return false;
            }
        }

        var nextSelection = requestedIds.ToArray();
        lock (_gate)
        {
            if (_selectedEndpointIds.SequenceEqual(nextSelection, StringComparer.OrdinalIgnoreCase))
            {
                error = null;
                return true;
            }

            _selectedEndpointIds = nextSelection;
        }

        error = null;
        SelectionChanged?.Invoke(
            this,
            new AudioDeviceSelectionChangedEventArgs(Array.AsReadOnly(nextSelection)));
        return true;
    }
}
