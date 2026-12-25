using System.Runtime.InteropServices;
using DualSync.Audio;
using DualSync.Core;
using DualSync.Devices;
using DualSync.App;
using DualSync.Platform.Windows;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace DualSync.Platform.Windows.Tests;

public sealed class WindowsAudioEndpointTests
{
    private static readonly int[] ProbeFrequencies = [970, 1570, 1230];

    [Fact]
    public async Task RecoversAfterPhysicalDefaultDisconnectAndReconnect()
    {
        var primary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_PRIMARY");
        var secondary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_SECONDARY");
        if (Environment.GetEnvironmentVariable("DUALSYNC_HOTPLUG") != "1" ||
            string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
        {
            Assert.Skip("Opt into manual hotplug with DUALSYNC_HOTPLUG=1 and both render IDs.");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var token = timeout.Token;
        var source = new WindowsAudioEndpointSource();
        await using var devices = new AudioDeviceService(source, new WindowsAudioEndpointMonitor());
        var selection = new AudioDeviceSelectionService(source);
        Assert.True(selection.TrySetSelection([secondary], out var error), error);
        await using var engine = new AudioRoutingEngine(new WindowsLoopbackCaptureService(),
            new WindowsAudioOutputWorkerFactory(), resolveDefault: async ct =>
                (await devices.EnumerateRenderEndpointsAsync(ct)).SingleOrDefault(e => e.IsDefault &&
                    e.State == AudioEndpointState.Active)?.Id);
        await using var coordinator = new AudioRoutingCoordinator(devices, selection, engine);
        var trace = Path.Combine(Path.GetTempPath(), $"DualSync-hotplug-{Guid.NewGuid():N}.log");
        void Record(string message) => File.AppendAllText(trace, $"{DateTimeOffset.Now:O} {message}\n");
        async Task ProbeAsync()
        {
            using var enumerator = new MMDeviceEnumerator();
            using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            Assert.Equal(primary, endpoint.ID, ignoreCase: true);
            Assert.Equal(primary, engine.CaptureEndpointId, ignoreCase: true);
            var output = Assert.Single(engine.Outputs);
            Assert.Equal(secondary, output.EndpointId, ignoreCase: true);
            Assert.Equal(AudioOutputWorkerState.Running, output.State);
            await VerifyProbeAsync(enumerator, endpoint, secondary, token);
        }
        async Task WaitForRouteAsync(string id, int count, long previous)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Assert.NotEqual(AudioRoutingState.Faulted, engine.State);
                if (engine.State == AudioRoutingState.Running && engine.CaptureGeneration > previous &&
                    string.Equals(engine.CaptureEndpointId, id, StringComparison.OrdinalIgnoreCase) &&
                    engine.Outputs.Count == count)
                {
                    return;
                }
                await Task.Delay(100, token);
            }
        }
        await coordinator.StartAsync(token);
        await ProbeAsync();
        var generation = engine.CaptureGeneration;
        Record($"Initial probe passed, generation {generation}. Disconnect primary.");
        await WaitForRouteAsync(secondary, 0, generation);
        generation = engine.CaptureGeneration;
        Record($"Fallback active, zero additional outputs, generation {generation}. Reconnect primary.");
        await WaitForRouteAsync(primary, 1, generation);
        await ProbeAsync();
        Record($"Restored probe passed, generation {engine.CaptureGeneration}.");
        await coordinator.StopAsync(token);
        await Task.Delay(TimeSpan.FromSeconds(6), token);
        Assert.Equal(AudioRoutingState.Stopped, engine.State);
        Assert.Empty(engine.Outputs);
        Assert.Null(engine.CaptureEndpointId);
        Record("Stopped with no workers or capture.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopsLiveWindowsCaptureDuringReplacement(bool shutdown)
    {
        var primary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_PRIMARY");
        var secondary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_SECONDARY");
        if (string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
        {
            Assert.Skip("Set both render IDs for live recovery cancellation.");
        }
        var token = TestContext.Current.CancellationToken;
        await using var engine = new AudioRoutingEngine(new WindowsLoopbackCaptureService(),
            new WindowsAudioOutputWorkerFactory());
        await engine.StartAsync(token);
        Assert.Equal(primary, engine.CaptureEndpointId, ignoreCase: true);
        await engine.AddOutputAsync(secondary, cancellationToken: token);
        Task? closing = null;
        engine.StateChanged += (_, args) =>
        {
            if (args.State == AudioRoutingState.Recovering)
            {
                // Request shutdown exactly at the transition. Never wait inside the callback.
                closing = shutdown ? engine.DisposeAsync().AsTask() : engine.StopAsync(token);
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.ReplaceCaptureAsync(token).WaitAsync(TimeSpan.FromSeconds(10), token));
        Assert.NotNull(closing);
        await closing.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.Equal(AudioRoutingState.Stopped, engine.State);
        Assert.Null(engine.CaptureEndpointId);
        Assert.Empty(engine.Outputs);
        if (!shutdown)
        {
            await engine.StartAsync(token);
            Assert.Equal(primary, engine.CaptureEndpointId, ignoreCase: true);
            await engine.StopAsync(token);
        }
    }

    private static double BinEnergy(float[] block, int frequency)
    {
        double real = 0, imaginary = 0;
        for (var i = 0; i < 4800; i++)
        {
            var angle = 2 * Math.PI * frequency * i / 48000;
            real += block[2 * i] * Math.Cos(angle);
            imaginary += block[2 * i] * Math.Sin(angle);
        }
        return 2 * (real * real + imaginary * imaginary) / 4800;
    }

    [Fact]
    public async Task RoutesTestToneToSpecifiedIndependentRenderEndpoint()
    {
        var primary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_PRIMARY");
        var secondary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_SECONDARY");
        if (string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
        {
            Assert.Skip("Set both test render IDs to opt into live playback and secondary loopback.");
        }

        var token = TestContext.Current.CancellationToken;
        using var devices = new MMDeviceEnumerator();
        using var source = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        Assert.Equal(primary, source.ID, ignoreCase: true);
        Assert.False(string.Equals(primary, secondary, StringComparison.OrdinalIgnoreCase));
        await using var engine = new AudioRoutingEngine(new WindowsLoopbackCaptureService(),
            new WindowsAudioOutputWorkerFactory());
        Exception? failure = null;
        engine.OutputFailed += (_, e) => failure = e.Error;
        engine.Faulted += (_, e) => failure = e.Error;
        await engine.StartAsync(token);
        Assert.Equal(primary, engine.CaptureEndpointId, ignoreCase: true);
        await engine.AddOutputAsync(secondary, cancellationToken: token);

        await VerifyProbeAsync(devices, source, secondary, token);
        Assert.Null(failure);
        Assert.Equal(AudioOutputWorkerState.Running, Assert.Single(engine.Outputs).State);
        await engine.StopAsync(token);
        Assert.Empty(engine.Outputs);
    }

    [Fact]
    public async Task DetectsProbeOnAlreadyRunningAppRoute()
    {
        var primary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_PRIMARY");
        var secondary = Environment.GetEnvironmentVariable("DUALSYNC_TEST_SECONDARY");
        if (Environment.GetEnvironmentVariable("DUALSYNC_OBSERVE_APP") != "1" ||
            string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
        {
            Assert.Skip("Start routing in DualSync, specify both test IDs and set DUALSYNC_OBSERVE_APP=1.");
        }
        using var devices = new MMDeviceEnumerator();
        using var source = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        Assert.Equal(primary, source.ID, ignoreCase: true);
        Assert.False(string.Equals(primary, secondary, StringComparison.OrdinalIgnoreCase));
        // Only observe. Creating a second engine here would hide a broken app route.
        await VerifyProbeAsync(devices, source, secondary, TestContext.Current.CancellationToken);
    }

    private static async Task VerifyProbeAsync(MMDeviceEnumerator devices, MMDevice source,
        string secondary, CancellationToken token)
    {
        Exception? failure = null;
        using var output = devices.GetDevice(secondary);
        using var buffer = new BoundedAudioBuffer(384_000, 8);
        await using var observer = new WasapiRecorderBuilder().WithDevice(output).WithSharedMode()
            .WithLoopbackCapture().WithFormat(WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat()).Build();
        observer.DataAvailable += (bytes, flags, _, _) =>
        {
            if ((flags & AudioClientBufferFlags.Silent) == 0) buffer.TryWrite(bytes);
        };
        observer.RecordingStopped += (_, e) => failure ??= e.Exception;
        observer.StartRecording();
        var blocks = 0;
        double strongest = 0;
        try
        {
            await using var player = new WasapiPlayerBuilder().WithDevice(source).WithSharedMode().Build();
            player.Init(new ProbeTone());
            player.PlaybackStopped += (_, e) => failure ??= e.Exception;
            player.Play();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            var block = new float[4800 * 2];
            var filled = 0;
            var matches = 0;
            var consecutive = 0;
            while (matches < ProbeFrequencies.Length && await buffer.WaitToReadAsync(timeout.Token))
            {
                filled += buffer.TryRead(MemoryMarshal.AsBytes(block.AsSpan(filled))) / sizeof(float);
                if (filled != block.Length) continue;
                // Require the ordered probe to stand out against both neighbouring frequency bins.
                var frequency = ProbeFrequencies[matches];
                var signal = BinEnergy(block, frequency);
                var noise = Math.Max(BinEnergy(block, frequency - 20), BinEnergy(block, frequency + 20));
                blocks++;
                strongest = Math.Max(strongest, signal);
                consecutive = signal > 0.0001 && signal > noise * 10 ? consecutive + 1 : 0;
                if (consecutive == 2)
                {
                    matches++;
                    consecutive = 0;
                }
                filled = 0;
            }
            Assert.Equal(3, matches);
            Assert.Null(failure);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"Probe timeout. Blocks {blocks}, signal {strongest}", failure);
        }
        finally
        {
            observer.StopRecording();
        }
    }

    private sealed class ProbeTone : IWaveProvider
    {
        private int _frame;
        public WaveFormat WaveFormat { get; } = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();

        public int Read(Span<byte> destination)
        {
            var samples = MemoryMarshal.Cast<byte, float>(destination);
            for (var i = 0; i < samples.Length; i += 2)
            {
                var frequency = ProbeFrequencies[_frame / 24000];
                samples[i] = samples[i + 1] = (float)(0.015 * Math.Sin(2 * Math.PI * frequency * _frame / 48000));
                _frame = (_frame + 1) % (24000 * ProbeFrequencies.Length);
            }
            return destination.Length;
        }
    }

    [Fact]
    public void RequestsNormalizedStereoFloatOutputFromWasapi()
    {
        var format = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();

        Assert.Equal(48_000, format.SampleRate);
        Assert.Equal(2, format.Channels);
        Assert.Equal(32, format.BitsPerSample);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, format.Encoding);
    }

    [Fact]
    public void OutputWaveProviderReturnsFloatSamplesAndRejectsIncompleteFrames()
    {
        using var buffer = new AudioOutputBuffer(AudioFormat.NormalizedLoopback, new AudioOutputSettings());
        float[] input = [0.25f, -0.25f, 0.5f, -0.5f];
        Assert.True(buffer.TryWriteSamples(input));
        var provider = new AudioOutputWaveProvider(AudioFormat.NormalizedLoopback, buffer);
        var bytes = new byte[input.Length * sizeof(float)];

        Assert.Equal(bytes.Length, provider.Read(bytes));
        Assert.Equal(input, MemoryMarshal.Cast<byte, float>(bytes).ToArray());
        Assert.Throws<ArgumentException>(() => provider.Read(new byte[7]));
    }

    [Fact]
    public void EnumeratesWindowsRenderEndpoints()
    {
        var endpoints = new WindowsAudioEndpointSource().EnumerateRenderEndpoints();

        Assert.All(endpoints, endpoint =>
        {
            Assert.False(string.IsNullOrWhiteSpace(endpoint.Id));
            Assert.False(string.IsNullOrWhiteSpace(endpoint.Name));
        });
        Assert.All(endpoints, endpoint => Assert.NotEqual(AudioEndpointState.Unknown, endpoint.State));
    }

    [Fact]
    public async Task CreatesAndDisposesCoreAudioLifecycleMonitor()
    {
        await using var monitor = new WindowsAudioEndpointMonitor();

        Assert.NotNull(monitor);
    }

    [Fact]
    public async Task StartsDefaultLoopbackCaptureWithNormalizedFloatFormatAndStopsCleanly()
    {
        var endpoints = new WindowsAudioEndpointSource().EnumerateRenderEndpoints();
        if (!endpoints.Any(endpoint => endpoint.IsDefault && endpoint.State == AudioEndpointState.Active))
        {
            Assert.Skip("This Windows host has no active default render endpoint.");
        }

        var service = new WindowsLoopbackCaptureService();
        await using var session = await service.StartDefaultEndpointAsync(TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(session.EndpointId));
        Assert.False(string.IsNullOrWhiteSpace(session.EndpointName));
        Assert.Equal(AudioFormat.NormalizedLoopback, session.Format);
        Assert.Equal(AudioCaptureState.Capturing, session.State);

        await session.DisposeAsync();

        Assert.Equal(AudioCaptureState.Stopped, session.State);
        Assert.Null(session.CompletionError);
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CaptureSessionCanStopDisposeAndRestart()
    {
        var service = new WindowsLoopbackCaptureService();

        var first = await service.StartDefaultEndpointAsync(TestContext.Current.CancellationToken);
        await first.DisposeAsync();
        Assert.Equal(AudioCaptureState.Stopped, first.State);
        Assert.Null(first.CompletionError);

        var second = await service.StartDefaultEndpointAsync(TestContext.Current.CancellationToken);
        await second.DisposeAsync();
        Assert.Equal(AudioCaptureState.Stopped, second.State);
        Assert.Null(second.CompletionError);
    }

    [Fact]
    public async Task CapturesSamplesFromSystemMixWhenAudioIsPlaying()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("DUALSYNC_EXPECT_SYSTEM_AUDIO"),
                "1",
                StringComparison.Ordinal))
        {
            Assert.Skip("Set DUALSYNC_EXPECT_SYSTEM_AUDIO=1 and play audio to run this hardware smoke test.");
        }

        var service = new WindowsLoopbackCaptureService();
        await using var session = await service.StartDefaultEndpointAsync(TestContext.Current.CancellationToken);
        // Keep the reader idle longer than the 500 ms managed ring so active loopback
        // packets overflow and the live dropped-frame counter can be checked.
        await Task.Delay(TimeSpan.FromMilliseconds(750), TestContext.Current.CancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var samples = new float[session.Format.SampleRate * session.Format.ChannelCount / 10];
        long totalSamples = 0;
        var peak = 0.0f;

        while (totalSamples < session.Format.SampleRate * session.Format.ChannelCount)
        {
            var read = await session.ReadAsync(samples, timeout.Token);
            if (read == 0)
            {
                break;
            }

            totalSamples += read;
            for (var index = 0; index < read; index++)
            {
                Assert.True(float.IsFinite(samples[index]));
                peak = Math.Max(peak, Math.Abs(samples[index]));
            }

            if (peak > 0.0001f)
            {
                break;
            }
        }

        Assert.True(totalSamples > 0, "No loopback samples arrived while system audio was expected.");
        Assert.True(peak > 0.0001f, "Loopback samples contained no measurable signal.");
        Assert.Equal(AudioFormat.NormalizedLoopback, session.Format);
        Assert.Equal(0, totalSamples % session.Format.ChannelCount);
        Assert.True(session.DroppedFrames > 0, "The live capture did not report the induced ring overflow.");

        await session.DisposeAsync();
        Assert.Equal(AudioCaptureState.Stopped, session.State);
        Assert.Null(session.CompletionError);
    }
}
