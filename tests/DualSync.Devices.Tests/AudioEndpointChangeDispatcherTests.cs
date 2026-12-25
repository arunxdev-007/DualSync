using System.Collections.Concurrent;
using DualSync.Core;
using DualSync.Devices;

namespace DualSync.Devices.Tests;

public sealed class AudioEndpointChangeDispatcherTests
{
    [Fact]
    public async Task DispatchesArrivalRemovalStateAndDefaultChangesAwayFromPublisher()
    {
        await using var dispatcher = new AudioEndpointChangeDispatcher();
        AudioEndpointChange[] expected =
        [
            new(AudioEndpointChangeKind.Added, "new-device", Flow: AudioEndpointFlow.Render),
            new(AudioEndpointChangeKind.StateChanged, "new-device", AudioEndpointState.Active,
                AudioEndpointFlow.Render),
            new(AudioEndpointChangeKind.DefaultChanged, "new-device", Flow: AudioEndpointFlow.Render),
            new(AudioEndpointChangeKind.Removed, "new-device", Flow: AudioEndpointFlow.Render)
        ];
        var received = new ConcurrentQueue<AudioEndpointChange>();
        var raisedInsidePublisher = new ConcurrentQueue<bool>();
        using var publisherActive = new ThreadLocal<bool>(() => false);
        var allReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.EndpointChanged += (_, change) =>
        {
            raisedInsidePublisher.Enqueue(publisherActive.Value);
            received.Enqueue(change);
            if (received.Count == expected.Length)
            {
                allReceived.TrySetResult();
            }
        };

        foreach (var change in expected)
        {
            publisherActive.Value = true;
            var published = dispatcher.TryPublish(change);
            publisherActive.Value = false;
            Assert.True(published);
        }

        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(expected, received.ToArray());
        Assert.All(raisedInsidePublisher, wasInline => Assert.False(wasInline));
    }

    [Fact]
    public async Task RejectsNotificationsAfterDisposal()
    {
        var dispatcher = new AudioEndpointChangeDispatcher();
        await dispatcher.DisposeAsync();

        Assert.False(dispatcher.TryPublish(new AudioEndpointChange(AudioEndpointChangeKind.Removed, "speaker")));
        await dispatcher.DisposeAsync();
    }
}
