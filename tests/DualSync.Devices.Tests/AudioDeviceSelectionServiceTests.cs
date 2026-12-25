using DualSync.Core;
using DualSync.Devices;

namespace DualSync.Devices.Tests;

public sealed class AudioDeviceSelectionServiceTests
{
    private static readonly IReadOnlyList<AudioEndpointDescriptor> Endpoints =
    [
        new("primary", "Default speakers", "ROOT\\AUDIO", AudioEndpointState.Active,
            AudioEndpointTransport.Unknown, IsDefault: true),
        new("secondary", "USB headset", "USB\\VID_1234", AudioEndpointState.Active,
            AudioEndpointTransport.Unknown, IsDefault: false),
        new("disabled", "Disabled speaker", "HDAUDIO\\FUNC_01", AudioEndpointState.Disabled,
            AudioEndpointTransport.Unknown, IsDefault: false)
    ];
    private static readonly string[] SelectedSecondaryExpected = ["secondary"];

    [Fact]
    public void SelectsActiveAdditionalRenderEndpoint()
    {
        var source = new FakeEndpointSource(Endpoints);
        var service = new AudioDeviceSelectionService(source);

        var accepted = service.TrySetSelection(["secondary"], out var error);

        Assert.True(accepted);
        Assert.Null(error);
        Assert.Equal(SelectedSecondaryExpected, service.SelectedEndpointIds);
    }

    [Fact]
    public void RejectsDefaultEndpointToPreventLoopbackFeedback()
    {
        var service = new AudioDeviceSelectionService(new FakeEndpointSource(Endpoints));

        var accepted = service.TrySetSelection(["primary"], out var error);

        Assert.False(accepted);
        Assert.Contains("default render endpoint", error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(service.SelectedEndpointIds);
    }

    [Fact]
    public void RejectsInactiveUnavailableAndDuplicateEndpoints()
    {
        var service = new AudioDeviceSelectionService(new FakeEndpointSource(Endpoints));

        Assert.False(service.TrySetSelection(["disabled"], out _));
        Assert.False(service.TrySetSelection(["missing"], out _));
        Assert.False(service.TrySetSelection(["secondary", "SECONDARY"], out _));
    }

    [Fact]
    public void InvalidUpdateLeavesPreviousSelectionUnchanged()
    {
        var service = new AudioDeviceSelectionService(new FakeEndpointSource(Endpoints));
        Assert.True(service.TrySetSelection(["secondary"], out _));

        Assert.False(service.TrySetSelection(["disabled"], out _));

        Assert.Equal(SelectedSecondaryExpected, service.SelectedEndpointIds);
    }

    [Fact]
    public void RaisesSelectionChangedOnlyWhenSelectionChanges()
    {
        var service = new AudioDeviceSelectionService(new FakeEndpointSource(Endpoints));
        var changeCount = 0;
        service.SelectionChanged += (_, _) => changeCount++;

        Assert.True(service.TrySetSelection(["secondary"], out _));
        Assert.True(service.TrySetSelection(["secondary"], out _));

        Assert.Equal(1, changeCount);
    }

    private sealed class FakeEndpointSource(IReadOnlyList<AudioEndpointDescriptor> endpoints)
        : IAudioEndpointSource
    {
        public IReadOnlyList<AudioEndpointDescriptor> EnumerateRenderEndpoints() => endpoints;
    }
}
