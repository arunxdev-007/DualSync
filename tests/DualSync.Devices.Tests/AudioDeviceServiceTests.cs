using DualSync.Core;
using DualSync.Devices;

namespace DualSync.Devices.Tests;

public sealed class AudioDeviceServiceTests
{
    [Fact]
    public async Task EnumeratesEndpointsOnItsAsyncBoundary()
    {
        await using var service = new AudioDeviceService(
            new FakeEndpointSource(),
            new FakeEndpointMonitor());

        var endpoints = await service.EnumerateRenderEndpointsAsync(TestContext.Current.CancellationToken);

        Assert.Single(endpoints);
        Assert.Equal("speakers", endpoints[0].Id);
    }

    [Fact]
    public async Task ForwardsEndpointLifecycleNotifications()
    {
        var monitor = new FakeEndpointMonitor();
        await using var service = new AudioDeviceService(new FakeEndpointSource(), monitor);
        AudioEndpointChange? received = null;
        service.EndpointChanged += (_, change) => received = change;
        var expected = new AudioEndpointChange(
            AudioEndpointChangeKind.StateChanged,
            "speakers",
            AudioEndpointState.Unplugged,
            AudioEndpointFlow.Render);

        monitor.Raise(expected);

        Assert.Equal(expected, received);
    }

    private sealed class FakeEndpointSource : IAudioEndpointSource
    {
        public IReadOnlyList<AudioEndpointDescriptor> EnumerateRenderEndpoints() =>
        [
            new("speakers", "Speakers", "HDAUDIO", AudioEndpointState.Active,
                AudioEndpointTransport.Unknown, IsDefault: true)
        ];
    }

    private sealed class FakeEndpointMonitor : IAudioEndpointMonitor
    {
        public event EventHandler<AudioEndpointChange>? EndpointChanged;

        public void Raise(AudioEndpointChange change) => EndpointChanged?.Invoke(this, change);

        public ValueTask DisposeAsync()
        {
            EndpointChanged = null;
            return ValueTask.CompletedTask;
        }
    }
}
