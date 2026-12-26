using System.Threading.Channels;
using DualSync.Audio;
using DualSync.Core;

namespace DualSync.Audio.Tests;

public sealed class AudioRoutingEngineTests
{
    private static readonly AudioFormat TestFormat = AudioFormat.NormalizedLoopback;

    [Fact]
    public async Task ExplicitSourceSurvivesReplacementAndNeverFollowsDefault()
    {
        var token = TestContext.Current.CancellationToken;
        var capture = new FakeCaptureService(TestFormat) { DefaultId = "virtual" };
        await using var engine = new AudioRoutingEngine(capture, new FakeOutputWorkerFactory(),
            resolveDefault: _ => Task.FromResult<string?>("speakers"));
        await engine.StartFromEndpointAsync("virtual", token);
        await engine.AddOutputAsync("speakers", cancellationToken: token);
        await engine.AddOutputAsync("buds", cancellationToken: token);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.AddOutputAsync("VIRTUAL", cancellationToken: token));
        await engine.CheckDefaultAsync(engine.CaptureGeneration, "buds", token);
        Assert.Equal(1, capture.StartCount);
        await engine.ReplaceCaptureAsync(token);
        Assert.Equal(2, capture.ExplicitStarts);
        Assert.Equal("virtual", engine.CaptureEndpointId);
        Assert.Equal(2, engine.Outputs.Count);
        await engine.StopAsync(token);
        capture.DefaultId = "speakers";
        await engine.StartAsync(token);
        Assert.Equal("speakers", engine.CaptureEndpointId);
        Assert.Equal(2, capture.ExplicitStarts);
    }

    [Fact]
    public async Task RejectsWrongCaptureSourceAndCleansUp()
    {
        var capture = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(capture, new FakeOutputWorkerFactory());
        await Assert.ThrowsAsync<IOException>(() =>
            engine.StartFromEndpointAsync("virtual", TestContext.Current.CancellationToken));
        Assert.Equal(0, capture.ActiveSessionCount);
        Assert.Null(engine.CaptureEndpointId);
    }

    [Fact]
    public async Task FansOneCaptureIntoIndependentOutputWorkers()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        await using var engine = new AudioRoutingEngine(captureService, factory);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var quieter = await engine.AddOutputAsync(
            "device-a",
            new AudioOutputSettings(volume: 0.5),
            TestContext.Current.CancellationToken);
        var normal = await engine.AddOutputAsync(
            "device-b",
            cancellationToken: TestContext.Current.CancellationToken);
        float[] packet = [0.2f, -0.2f];

        captureService.LastSession!.Push(packet);
        await Task.WhenAll(
            factory.WaitForWriteAsync("device-a"),
            factory.WaitForWriteAsync("device-b"))
            .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        float[] quieterOutput = new float[2];
        float[] normalOutput = new float[2];
        Assert.Equal(2, factory.Get("device-a").Buffer.Read(quieterOutput));
        Assert.Equal(2, factory.Get("device-b").Buffer.Read(normalOutput));
        Assert.Equal(new[] { 0.1f, -0.1f }, quieterOutput);
        Assert.Equal(packet, normalOutput);
        Assert.Equal(AudioOutputWorkerState.Running, quieter.State);
        Assert.Equal(AudioOutputWorkerState.Running, normal.State);
    }

    [Fact]
    public async Task OutputStartFailureDoesNotStopOtherWorkers()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory { FailingEndpointId = "broken" };
        await using var engine = new AudioRoutingEngine(captureService, factory);
        var failureCount = 0;
        engine.OutputFailed += (_, args) =>
        {
            Assert.Equal("broken", args.EndpointId);
            failureCount++;
        };

        await engine.StartAsync(TestContext.Current.CancellationToken);
        var healthy = await engine.AddOutputAsync(
            "healthy",
            cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AddOutputAsync(
            "broken",
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, failureCount);
        Assert.Equal(AudioRoutingState.Running, engine.State);
        Assert.Single(engine.Outputs);
        Assert.Equal("healthy", healthy.EndpointId);
    }

    [Fact]
    public async Task RemovingOneOutputLeavesOtherOutputActiveAndDisposesOnlyRemovedWorker()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        await using var engine = new AudioRoutingEngine(captureService, factory);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var removed = await engine.AddOutputAsync(
            "removed",
            cancellationToken: TestContext.Current.CancellationToken);
        var retained = await engine.AddOutputAsync(
            "retained",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(await engine.RemoveOutputAsync("removed", TestContext.Current.CancellationToken));
        Assert.False(await engine.RemoveOutputAsync("missing", TestContext.Current.CancellationToken));
        Assert.Equal(AudioOutputWorkerState.Stopped, factory.Get(removed.EndpointId).State);

        float[] packet = [0.3f, 0.4f];
        captureService.LastSession!.Push(packet);
        await factory.WaitForWriteAsync("retained")
            .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(AudioOutputWorkerState.Running, retained.State);
        Assert.Equal(0, factory.Get("removed").Buffer.BufferedFrames);
    }

    [Fact]
    public async Task StopAndDisposeAreIdempotentAndReleaseCaptureAndWorkers()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        var engine = new AudioRoutingEngine(captureService, factory);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var worker = await engine.AddOutputAsync(
            "device-a",
            cancellationToken: TestContext.Current.CancellationToken);

        await engine.StopAsync(TestContext.Current.CancellationToken);
        await engine.StopAsync(TestContext.Current.CancellationToken);
        await engine.DisposeAsync();
        await engine.DisposeAsync();

        Assert.Equal(AudioRoutingState.Stopped, engine.State);
        Assert.Equal(AudioOutputWorkerState.Stopped, factory.Get(worker.EndpointId).State);
        Assert.Equal(1, captureService.LastSession!.DisposeCount);
        Assert.Empty(engine.Outputs);
    }

    [Fact]
    public async Task CaptureFaultAutomaticallyReplacesDisposedSession()
    {
        var captureService = new FakeCaptureService(TestFormat);
        captureService.BeforeStart = (count, _) =>
        {
            if (count > 1)
            {
                Assert.Equal(0, captureService.ActiveSessionCount);
            }
            return Task.CompletedTask;
        };
        await using var engine = new AudioRoutingEngine(captureService, new FakeOutputWorkerFactory());
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var firstSession = captureService.LastSession!;
        var running = NextRunning(engine);
        firstSession.Fail(new IOException("Simulated capture failure."));
        await running.WaitAsync(
            TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        Assert.Equal(AudioCaptureState.Stopped, firstSession.State);
        Assert.Equal(1, firstSession.DisposeCount);
        Assert.Equal(2, captureService.StartCount);
        Assert.Equal(AudioRoutingState.Running, engine.State);
    }

    [Fact]
    public async Task ConcurrentReplacementRequestsAreSerialized()
    {
        var captureService = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(captureService, new FakeOutputWorkerFactory());
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var oldSession = captureService.LastSession!;

        await Task.WhenAll(
            engine.ReplaceCaptureAsync(TestContext.Current.CancellationToken),
            engine.ReplaceCaptureAsync(TestContext.Current.CancellationToken));

        Assert.Equal(3, captureService.StartCount);
        Assert.Equal(1, oldSession.DisposeCount);
        Assert.Equal(1, captureService.ActiveSessionCount);
        Assert.Equal(AudioRoutingState.Running, engine.State);
    }

    [Fact]
    public async Task LateOldSessionFailureCannotFaultReplacementGeneration()
    {
        var captureService = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(captureService, new FakeOutputWorkerFactory());
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var oldSession = captureService.LastSession!;

        await engine.ReplaceCaptureAsync(TestContext.Current.CancellationToken);
        oldSession.Fail(new IOException("Late old-session failure."));
        await engine.CheckDefaultAsync(engine.CaptureGeneration - 2, "changed", TestContext.Current.CancellationToken);

        Assert.Equal(2, captureService.StartCount);
        Assert.Equal(AudioRoutingState.Running, engine.State);
    }

    [Fact]
    public async Task RecoveryStopsAfterThreeFailedReplacementAttempts()
    {
        var captureService = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(captureService, new FakeOutputWorkerFactory());
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.StateChanged += (_, args) =>
        {
            if (args.State == AudioRoutingState.Faulted) faulted.TrySetResult();
        };
        await engine.StartAsync(TestContext.Current.CancellationToken);
        captureService.FailNextStarts = 3;
        captureService.LastSession!.Fail(new IOException("Capture failed."));

        await faulted.Task.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);

        Assert.Equal(4, captureService.StartCount);
        Assert.Equal(0, captureService.ActiveSessionCount);
    }

    [Fact]
    public async Task ShutdownDuringRecoveryCancelsLateCaptureStart()
    {
        var captureService = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(captureService, new FakeOutputWorkerFactory());
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var enteredStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        captureService.BeforeStart = async (count, token) =>
        {
            if (count >= 2)
            {
                enteredStart.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        };
        captureService.LastSession!.Fail(new IOException("Capture failed."));
        await enteredStart.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        await engine.DisposeAsync();

        Assert.Equal(AudioRoutingState.Stopped, engine.State);
        Assert.Equal(0, captureService.ActiveSessionCount);
        Assert.Equal(2, captureService.StartCount);
    }

    [Fact]
    public async Task ReplacementAdvancesGenerationAndRestoresIndependentOutputSettings()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        await using var engine = new AudioRoutingEngine(captureService, factory);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var firstGeneration = engine.CaptureGeneration;
        var settings = new AudioOutputSettings(volume: 0.4, isMuted: true);
        await engine.AddOutputAsync("speaker-a", settings, TestContext.Current.CancellationToken);

        await engine.ReplaceCaptureAsync(TestContext.Current.CancellationToken);

        Assert.True(engine.CaptureGeneration > firstGeneration);
        Assert.Equal(2, captureService.StartCount);
        Assert.Equal(1, captureService.ActiveSessionCount);
        Assert.Equal(settings, engine.Outputs.Single().Settings);
        Assert.Equal(AudioOutputWorkerState.Running, engine.Outputs.Single().State);
    }

    [Fact]
    public async Task CaptureDisposeFailureDoesNotSkipOutputWorkerCleanup()
    {
        var captureService = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        var engine = new AudioRoutingEngine(captureService, factory);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        var capture = captureService.LastSession!;
        await engine.AddOutputAsync("speaker", cancellationToken: TestContext.Current.CancellationToken);
        var output = factory.Get("speaker");
        capture.ThrowOnDispose = true;

        await Assert.ThrowsAsync<AggregateException>(() => engine.StopAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, capture.DisposeCount);
        Assert.Equal(AudioOutputWorkerState.Stopped, output.State);
        await engine.DisposeAsync();
    }

    private static Task NextRunning(AudioRoutingEngine engine)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.StateChanged += (_, args) =>
        {
            if (args.State == AudioRoutingState.Running) ready.TrySetResult();
        };
        return ready.Task;
    }

    [Fact]
    public async Task CompletionWithoutReadResultRestartsCapture()
    {
        var service = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(service, new FakeOutputWorkerFactory());
        var token = TestContext.Current.CancellationToken;
        await engine.StartAsync(token);
        var running = NextRunning(engine);
        service.LastSession!.CompleteOnly();
        await running.WaitAsync(TimeSpan.FromSeconds(3), token);
        Assert.Equal(2, service.StartCount);
        Assert.Equal(1, service.ActiveSessionCount);
    }

    [Fact]
    public async Task DefaultChangesCoalesceAndStaleOpenIsDiscarded()
    {
        var service = new FakeCaptureService(TestFormat);
        string current = "default";
        await using var engine = new AudioRoutingEngine(service, new FakeOutputWorkerFactory(),
            resolveDefault: _ => Task.FromResult<string?>(current));
        var token = TestContext.Current.CancellationToken;
        await engine.StartAsync(token);
        var generation = engine.CaptureGeneration;
        await engine.CheckDefaultAsync(generation, current, token);
        Assert.Equal(1, service.StartCount);
        current = "new";
        service.BeforeStart = (count, _) =>
        {
            if (count == 3) service.DefaultId = current;
            return Task.CompletedTask;
        };
        await Task.WhenAll(engine.CheckDefaultAsync(generation, current, token),
            engine.CheckDefaultAsync(generation, current, token));
        Assert.Equal("new", engine.CaptureEndpointId);
        Assert.Equal(3, service.StartCount);
        Assert.Equal(1, service.ActiveSessionCount);
    }

    [Fact]
    public async Task StopCancelsPendingReplacementAndAllowsFreshStart()
    {
        var token = TestContext.Current.CancellationToken;
        var service = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(service, new FakeOutputWorkerFactory());
        await engine.StartAsync(token);
        service.BeforeStart = (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);
        var pending = engine.ReplaceCaptureAsync(token);
        await service.WaitForStartCountAsync(2).WaitAsync(TimeSpan.FromSeconds(3), token);
        await engine.StopAsync(token).WaitAsync(TimeSpan.FromSeconds(3), token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, service.ActiveSessionCount);
        service.BeforeStart = null;
        await engine.StartAsync(token);
        Assert.Equal(1, service.ActiveSessionCount);
    }

    [Fact]
    public async Task FailedTeardownBlocksLaterCaptureOpens()
    {
        var token = TestContext.Current.CancellationToken;
        var service = new FakeCaptureService(TestFormat);
        await using var engine = new AudioRoutingEngine(service, new FakeOutputWorkerFactory());
        await engine.StartAsync(token);
        service.LastSession!.ThrowOnDispose = true;
        await Assert.ThrowsAsync<AggregateException>(() => engine.StopAsync(token));
        await engine.StopAsync(token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(token));
        Assert.Equal(1, service.StartCount);
    }

    [Fact]
    public async Task RecoveryCannotRouteIntoNewSourceOrReplayOldQueue()
    {
        var token = TestContext.Current.CancellationToken;
        var service = new FakeCaptureService(TestFormat);
        var factory = new FakeOutputWorkerFactory();
        await using var engine = new AudioRoutingEngine(service, factory);
        await engine.StartAsync(token);
        await engine.AddOutputAsync("speaker", cancellationToken: token);
        await engine.AddOutputAsync("next", cancellationToken: token);
        var previous = factory.Get("speaker");
        service.LastSession!.Push([0.8f, 0.5f]);
        await previous.WaitForWriteAsync().WaitAsync(TimeSpan.FromSeconds(2), token);
        service.DefaultId = "next";
        await engine.CheckDefaultAsync(engine.CaptureGeneration, "next", token);
        Assert.Equal("speaker", Assert.Single(engine.Outputs).EndpointId);
        Assert.Equal(AudioOutputWorkerState.Stopped, previous.State);
        Assert.Equal(0, factory.Get("speaker").Buffer.BufferedFrames);
    }

    private sealed class FakeCaptureService(AudioFormat format) : IAudioLoopbackCaptureService
    {
        private int _activeSessionCount;
        public FakeCaptureSession? LastSession { get; private set; }

        private int _startCount;
        private readonly TaskCompletionSource _secondStart = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int StartCount => Volatile.Read(ref _startCount);

        public Task WaitForStartCountAsync(int count) => count <= StartCount
            ? Task.CompletedTask
            : _secondStart.Task;

        public int ActiveSessionCount => Volatile.Read(ref _activeSessionCount);
        public string DefaultId { get; set; } = "default";
        public int FailNextStarts { get; set; }
        public Func<int, CancellationToken, Task>? BeforeStart { get; set; }

        public int ExplicitStarts { get; private set; }
        public Task<IAudioLoopbackCaptureSession> StartEndpointAsync(string endpointId, CancellationToken cancellationToken)
        {
            Assert.Equal("virtual", endpointId);
            ExplicitStarts++;
            return StartDefaultEndpointAsync(cancellationToken);
        }

        public async Task<IAudioLoopbackCaptureSession> StartDefaultEndpointAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Interlocked.Increment(ref _startCount);
            if (count >= 2)
            {
                _secondStart.TrySetResult();
            }
            if (BeforeStart is not null)
            {
                await BeforeStart(count, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (FailNextStarts > 0)
            {
                FailNextStarts--;
                throw new IOException("Simulated replacement startup failure.");
            }

            Interlocked.Increment(ref _activeSessionCount);
            LastSession = new FakeCaptureSession(format, () => Interlocked.Decrement(ref _activeSessionCount)) { EndpointId = DefaultId };
            return LastSession;
        }

    }

    private sealed class FakeCaptureSession(AudioFormat format, Action onDispose) : IAudioLoopbackCaptureSession
    {
        private readonly Channel<float[]> _packets = Channel.CreateUnbounded<float[]>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _state = (int)AudioCaptureState.Capturing;
        private int _disposeCount;
        private Exception? _completionError;
        public void CompleteOnly() => _completion.TrySetResult();
        public bool ThrowOnDispose { get; set; }

        public string EndpointId { get; init; } = "default";

        public string EndpointName => "Default";

        public AudioFormat Format { get; } = format;

        public AudioCaptureState State => (AudioCaptureState)Volatile.Read(ref _state);

        public long DroppedFrames => 0;

        public Exception? CompletionError => Volatile.Read(ref _completionError);

        public Task Completion => _completion.Task;

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public void Push(float[] samples) => _packets.Writer.TryWrite(samples);

        public void Fail(Exception error)
        {
            Volatile.Write(ref _completionError, error);
            _packets.Writer.TryComplete(error);
            _completion.TrySetResult();
        }

        public async ValueTask<int> ReadAsync(Memory<float> destination, CancellationToken cancellationToken = default)
        {
            float[] packet;
            try
            {
                packet = await _packets.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                return 0;
            }

            if (packet.Length > destination.Length)
            {
                throw new InvalidOperationException("Test packet exceeds its destination.");
            }

            packet.CopyTo(destination);
            return packet.Length;
        }

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref _disposeCount);
            onDispose();
            Volatile.Write(ref _state, (int)AudioCaptureState.Stopped);
            _packets.Writer.TryComplete();
            _completion.TrySetResult();
            if (ThrowOnDispose)
            {
                throw new IOException("Simulated capture disposal failure.");
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeOutputWorkerFactory : IAudioOutputWorkerFactory
    {
        private readonly Dictionary<string, FakeOutputWorker> _workers = new(StringComparer.OrdinalIgnoreCase);

        public string? FailingEndpointId { get; init; }

        public Task<IAudioOutputWorker> StartAsync(
            string endpointId,
            AudioFormat inputFormat,
            AudioOutputSettings settings,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(endpointId, FailingEndpointId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated output startup failure.");
            }

            var worker = new FakeOutputWorker(endpointId, inputFormat, settings);
            _workers[endpointId] = worker;
            return Task.FromResult<IAudioOutputWorker>(worker);
        }

        public FakeOutputWorker Get(string endpointId) => _workers[endpointId];

        public Task WaitForWriteAsync(string endpointId) => _workers[endpointId].WaitForWriteAsync();
    }

    private sealed class FakeOutputWorker(
        string endpointId,
        AudioFormat format,
        AudioOutputSettings settings) : IAudioOutputWorker
    {
        private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _state = (int)AudioOutputWorkerState.Running;

        public string EndpointId { get; } = endpointId;

        public string EndpointName => $"Output {EndpointId}";

        public AudioOutputWorkerState State => (AudioOutputWorkerState)Volatile.Read(ref _state);

        public AudioOutputBuffer Buffer { get; } = new(format, settings);

        public AudioOutputSettings Settings => Buffer.Settings;

        public Exception? Failure => null;

        public AudioOutputMetrics Metrics => new(Buffer.BufferedFrames, Buffer.DroppedFrames, Buffer.UnderrunFrames);

        public bool TryWriteSamples(ReadOnlySpan<float> samples)
        {
            var accepted = Buffer.TryWriteSamples(samples);
            if (accepted)
            {
                _written.TrySetResult();
            }

            return accepted;
        }

        public void UpdateSettings(AudioOutputSettings nextSettings) => Buffer.UpdateSettings(nextSettings);

        public Task WaitForWriteAsync() => _written.Task;

        public ValueTask DisposeAsync()
        {
            Buffer.Dispose();
            Volatile.Write(ref _state, (int)AudioOutputWorkerState.Stopped);
            return ValueTask.CompletedTask;
        }
    }
}
