using System.Runtime.InteropServices;
using DualSync.Core;
using DualSync.Devices;
using NAudio.CoreAudioApi;

namespace DualSync.Platform.Windows;

/// <summary>Enumerates Windows render endpoints and maps Core Audio metadata to platform-neutral models.</summary>
public sealed class WindowsAudioEndpointSource : IAudioEndpointSource
{
    public IReadOnlyList<AudioEndpointDescriptor> EnumerateRenderEndpoints()
    {
        using var enumerator = new MMDeviceEnumerator();
        var defaultEndpointId = GetDefaultEndpointId(enumerator);
        using var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All);
        var result = new List<AudioEndpointDescriptor>(endpoints.Count);

        for (var index = 0; index < endpoints.Count; index++)
        {
            using var endpoint = endpoints[index];

            try
            {
                var instanceId = TryGetConnectedHardwareId(endpoint) ?? TryGetInstanceId(endpoint);
                var name = endpoint.FriendlyName;
                result.Add(new AudioEndpointDescriptor(
                    endpoint.ID,
                    name,
                    instanceId,
                    MapState(endpoint.State),
                    IdentifyTransport(endpoint.ID, name, instanceId),
                    string.Equals(endpoint.ID, defaultEndpointId, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception exception) when (
                exception is COMException or CoreAudioException or InvalidOperationException)
            {
                // An endpoint can disappear while a snapshot is being read. Keep the remaining
                // snapshot usable; a lifecycle notification will trigger a later refresh.
            }
        }

        return result.AsReadOnly();
    }

    private static string? GetDefaultEndpointId(MMDeviceEnumerator enumerator)
    {
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            return null;
        }

        // If the default lookup fails during a device-change race, fail this snapshot. Returning
        // null here would mark every endpoint as non-default and could permit routing into the
        // current system mix endpoint.
        using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return endpoint.ID;
    }

    private static string? TryGetInstanceId(MMDevice endpoint)
    {
        try
        {
            return endpoint.InstanceId;
        }
        catch (Exception exception) when (exception is COMException or CoreAudioException)
        {
            return null;
        }
    }

    private static string? TryGetConnectedHardwareId(MMDevice endpoint)
    {
        DeviceTopology? topology = null;
        Connector? connector = null;
        try
        {
            topology = endpoint.DeviceTopology;
            if (topology.ConnectorCount == 0)
            {
                return null;
            }

            connector = topology.GetConnector(0);
            return connector.IsConnected ? connector.ConnectedToDeviceId : null;
        }
        catch (Exception exception) when (exception is COMException or CoreAudioException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            (connector as IDisposable)?.Dispose();
            (topology as IDisposable)?.Dispose();
        }
    }

    private static AudioEndpointTransport IdentifyTransport(
        string endpointId,
        string friendlyName,
        string? instanceId)
    {
        if (ContainsBluetoothMarker(endpointId) ||
            ContainsBluetoothMarker(friendlyName) ||
            (instanceId is not null && ContainsBluetoothMarker(instanceId)))
        {
            return AudioEndpointTransport.Bluetooth;
        }

        return AudioEndpointTransport.Unknown;
    }

    private static bool ContainsBluetoothMarker(string value) =>
        value.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("BTH", StringComparison.OrdinalIgnoreCase);

    private static AudioEndpointState MapState(DeviceState state) => state switch
    {
        DeviceState.Active => AudioEndpointState.Active,
        DeviceState.Disabled => AudioEndpointState.Disabled,
        DeviceState.NotPresent => AudioEndpointState.NotPresent,
        DeviceState.Unplugged => AudioEndpointState.Unplugged,
        _ => AudioEndpointState.Unknown
    };
}
