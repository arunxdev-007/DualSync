using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSync.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DualSync.Platform.Windows;

/// <summary>Direct playback with a common start time. A null extra ID is for testing an existing route.</summary>
public static class PairedPlayback
{
    public static Task PlayAsync(string primaryId, string? extraId, int delayMs, string? path, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryId);
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delayMs, 1000);
        if (string.Equals(primaryId, extraId, StringComparison.OrdinalIgnoreCase) ||
            (extraId is null && (path is not null || delayMs != 0)))
        {
            throw new ArgumentException("Choose two distinct outputs for local playback.", nameof(extraId));
        }

        return Task.Run(() => RunAsync(primaryId, extraId, delayMs, path, false, token), token);
    }

    public static Task TestVirtualSourceAsync(string sourceId, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return Task.Run(() => RunAsync(sourceId, null, 0, null, true, token), token);
    }

    private static async Task RunAsync(string primaryId, string? extraId, int delayMs, string? path, bool virtualTest, CancellationToken token)
    {
        using var devices = new MMDeviceEnumerator();
        using var primary = virtualTest ? devices.GetDevice(primaryId) : devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        if (!string.Equals(primary.ID, primaryId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Windows output changed. Refresh devices before playing.");
        }

        using var extra = extraId is null ? null : devices.GetDevice(extraId);
        using var file = path is null ? null : new AudioFileReader(path);
        IWaveProvider input = (IWaveProvider?)file ?? new LatencyPulses(virtualTest ? 0.05 : 0.015);
        var format = input.WaveFormat;
        if (format.Channels is < 1 or > 2 || format.BitsPerSample != 32 || format.SampleRate is < 8000 or > 192000)
        {
            throw new NotSupportedException("Use a mono or stereo audio file at 8–192 kHz.");
        }

        using var first = new TimedStream(format, delayMs);
        using var second = extra is null ? null : new TimedStream(format, 0);
        await using var speaker = CreatePlayer(primary);
        await using var other = extra is null ? null : CreatePlayer(extra);
        var done = Attach(speaker, first);
        var otherDone = other is null ? Task.CompletedTask : Attach(other, second!);
        var chunk = new byte[4096 * format.BlockAlign];
        var started = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (done.IsCompleted || (other != null && otherDone.IsCompleted))
            {
                await (done.IsCompleted ? done : otherDone).ConfigureAwait(false);
                throw new InvalidOperationException("Playback stopped before the end of the file.");
            }
            if (first.FreeBytes < chunk.Length || (second != null && second.FreeBytes < chunk.Length))
            {
                await Task.Delay(10, token).ConfigureAwait(false);
                continue;
            }

            // Decode once, away from both device callbacks.
            var read = input.Read(chunk.AsSpan());
            if (read == 0)
            {
                first.Buffer.Complete();
                second?.Buffer.Complete();
            }
            else
            {
                first.Buffer.TryWrite(chunk.AsSpan(0, read));
                second?.Buffer.TryWrite(chunk.AsSpan(0, read));
            }

            if (!started && (read == 0 || first.Buffer.AvailableFrames >= format.SampleRate / 2))
            {
                if (first.Buffer.AvailableFrames == 0)
                {
                    throw new InvalidDataException("This file contains no playable audio.");
                }
                token.ThrowIfCancellationRequested();
                other?.Play();
                speaker.Play();
                // Bluetooth drivers can accept initial buffers and then pause while the
                // transport starts. Wait off the render threads for both clocks to run.
                var warmup = Stopwatch.StartNew();
                while (!first.WarmedUp || (second != null && !second.WarmedUp))
                {
                    if (done.IsCompleted || (other != null && otherDone.IsCompleted) ||
                        warmup.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        throw new InvalidOperationException("Audio output did not start. Check both devices and try again.");
                    }
                    await Task.Delay(10, token).ConfigureAwait(false);
                }
                var start = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 5;
                first.Arm(start);
                second?.Arm(start);
                started = true;
            }
            if (read == 0)
            {
                break;
            }
        }

        await Task.WhenAll(done, otherDone).WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
    }

    private static WasapiPlayer CreatePlayer(MMDevice device) =>
        new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithLatency(30).Build();

    private static Task Attach(WasapiPlayer player, TimedStream stream)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is { } error)
            {
                completion.TrySetException(error);
            }
            else if (stream.Starved)
            {
                completion.TrySetException(new IOException("Audio could not be decoded fast enough. Playback stopped."));
            }
            else
            {
                completion.TrySetResult();
            }
        };
        player.Init(stream);
        return completion.Task;
    }
}

internal sealed class TimedStream(WaveFormat format, int delayMs) : IWaveProvider, IDisposable
{
    private int _silentFrames;
    internal bool WarmedUp => Volatile.Read(ref _silentFrames) >= format.SampleRate * 3 / 4;
    private long _start;
    private int _padding = -1;
    public WaveFormat WaveFormat => format;
    internal BoundedAudioBuffer Buffer { get; } = new(format.AverageBytesPerSecond * 3, format.BlockAlign);
    internal int FreeBytes => Buffer.CapacityBytes - Buffer.AvailableBytes;
    internal bool Starved { get; private set; }

    internal void Arm(long timestamp) => Volatile.Write(ref _start, timestamp);

    public int Read(Span<byte> destination) => ReadAt(destination, Stopwatch.GetTimestamp());

    internal int ReadAt(Span<byte> destination, long now)
    {
        if (_padding < 0)
        {
            var start = Volatile.Read(ref _start);
            if (start == 0)
            {
                destination.Clear();
                Volatile.Write(ref _silentFrames, _silentFrames + destination.Length / format.BlockAlign);
                return destination.Length;
            }

            _padding = (int)Math.Max(0, Math.Round(((start - now) / (double)Stopwatch.Frequency +
                delayMs / 1000d) * format.SampleRate)) * format.BlockAlign;
        }

        var silence = Math.Min(_padding, destination.Length);
        destination[..silence].Clear();
        _padding -= silence;
        var completed = Buffer.IsCompleted;
        var read = Buffer.TryRead(destination[silence..]);
        if (!completed && read + silence < destination.Length && !Buffer.IsCompleted)
        {
            Starved = true;
            return 0;
        }
        return silence + read;
    }

    public void Dispose() => Buffer.Dispose();
}

internal sealed class LatencyPulses(double amplitude = 0.015) : IWaveProvider
{
    private int _frame;
    public WaveFormat WaveFormat { get; } = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();

    public int Read(Span<byte> destination)
    {
        var samples = MemoryMarshal.Cast<byte, float>(destination);
        var frames = Math.Min(samples.Length / 2, 3 * 28800 - _frame);
        for (var i = 0; i < frames; i++, _frame++)
        {
            var t = _frame % 28800;
            var hz = (_frame / 28800) switch { 0 => 970, 1 => 1570, _ => 1230 };
            var envelope = Math.Clamp(Math.Min(t, 14400 - t) / 240d, 0, 1);
            samples[2 * i] = samples[2 * i + 1] =
                (float)(amplitude * envelope * Math.Sin(2 * Math.PI * hz * t / 48000));
        }
        return frames * 8;
    }
}
