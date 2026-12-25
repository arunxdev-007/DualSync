using System.Runtime.InteropServices;
using DualSync.Core;

namespace DualSync.Audio;

/// <summary>
/// A bounded per-output sample queue with independent delay, gain, mute, clipping protection,
/// and underrun/drop counters. One producer writes captured samples and one device callback reads.
/// </summary>
public sealed class AudioOutputBuffer : IDisposable
{
    private const int QueueCapacityMilliseconds = 500;
    private readonly BoundedAudioBuffer _buffer;
    private AudioOutputSettings _settings;
    private int _started;
    private long _underrunFrames;
    private int _disposed;

    public AudioOutputBuffer(AudioFormat format, AudioOutputSettings settings)
    {
        Format = format ?? throw new ArgumentNullException(nameof(format));
        ArgumentNullException.ThrowIfNull(settings);
        if (format.Encoding != AudioSampleEncoding.IeeeFloat || format.BitsPerSample != 32)
        {
            throw new ArgumentException("Output streams require 32-bit IEEE float samples.", nameof(format));
        }

        _settings = settings;
        var maximumDelayFrames = checked((long)format.SampleRate *
            (long)AudioOutputSettings.MaximumDelayOffset.TotalSeconds);
        var queueFrames = checked((long)format.SampleRate * QueueCapacityMilliseconds / 1_000);
        var capacityBytes = checked((int)((maximumDelayFrames + queueFrames) * format.BytesPerFrame));
        _buffer = new BoundedAudioBuffer(capacityBytes, format.BytesPerFrame);
    }

    public AudioFormat Format { get; }

    public AudioOutputSettings Settings => Volatile.Read(ref _settings);

    public int BufferedFrames => _buffer.AvailableFrames;

    public long DroppedFrames => _buffer.DroppedFrames;

    public long UnderrunFrames => Volatile.Read(ref _underrunFrames);

    /// <summary>Enqueues one complete packet. A full queue drops this packet without waiting.</summary>
    public bool TryWriteSamples(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _buffer.TryWriteFloatSamples(samples);
    }

    /// <summary>
    /// Applies new per-output settings. A delay change restarts the prefill gate so the new target
    /// offset is established before audio is released to the device callback.
    /// </summary>
    public void UpdateSettings(AudioOutputSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var previous = Interlocked.Exchange(ref _settings, settings);
        if (previous.DelayOffset != settings.DelayOffset)
        {
            Volatile.Write(ref _started, 0);
        }
    }

    /// <summary>
    /// Fills the output callback buffer completely. Initial samples wait until the requested delay
    /// and one render block are buffered; later shortages are padded with silence and counted.
    /// </summary>
    public int Read(Span<float> destination)
    {
        if (destination.Length % Format.ChannelCount != 0)
        {
            throw new ArgumentException("Output buffers must contain whole audio frames.", nameof(destination));
        }

        var frameCount = destination.Length / Format.ChannelCount;
        var settings = Settings;
        var delayFrames = checked((int)(settings.DelayOffset.TotalSeconds * Format.SampleRate));
        var availableFrames = _buffer.AvailableFrames;
        if (Volatile.Read(ref _started) == 0 && availableFrames < delayFrames + frameCount)
        {
            destination.Clear();
            return destination.Length;
        }

        Volatile.Write(ref _started, 1);
        var readableFrames = Math.Max(0, availableFrames - delayFrames);
        var framesToRead = Math.Min(frameCount, readableFrames);
        var samplesToRead = framesToRead * Format.ChannelCount;
        if (samplesToRead > 0)
        {
            var bytesRead = _buffer.TryRead(MemoryMarshal.AsBytes(destination[..samplesToRead]));
            samplesToRead = bytesRead / sizeof(float);
            framesToRead = samplesToRead / Format.ChannelCount;
        }

        destination[samplesToRead..].Clear();
        var missingFrames = frameCount - framesToRead;
        if (missingFrames > 0)
        {
            Interlocked.Add(ref _underrunFrames, missingFrames);
        }

        if (settings.IsMuted || settings.Volume == 0)
        {
            destination.Clear();
        }
        else
        {
            var gain = (float)settings.Volume;
            for (var index = 0; index < samplesToRead; index++)
            {
                destination[index] = Math.Clamp(destination[index] * gain, -1f, 1f);
            }
        }

        return destination.Length;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _buffer.Dispose();
        }
    }
}
