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
    // Only the render callback owns prefill state and the read cursor.
    private bool _started;
    private int _previousDelayFrames;
    private readonly int _reserveFrames;
    private readonly float[]? _driftBlock;
    private double _smoothedError;
    private double _correction;
    private long _underrunFrames;
    private int _disposed;

    public AudioOutputBuffer(AudioFormat format, AudioOutputSettings settings, int reserveMilliseconds = 0, bool stabilizeDelay = false)
    {
        Format = format ?? throw new ArgumentNullException(nameof(format));
        ArgumentNullException.ThrowIfNull(settings);
        if (format.Encoding != AudioSampleEncoding.IeeeFloat || format.BitsPerSample != 32)
        {
            throw new ArgumentException("Output streams require 32-bit IEEE float samples.", nameof(format));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(reserveMilliseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reserveMilliseconds, 100);
        _reserveFrames = (int)((long)format.SampleRate * reserveMilliseconds / 1000);
        if (stabilizeDelay && reserveMilliseconds >= 20)
        {
            _driftBlock = new float[checked((format.SampleRate / 10 + 1) * format.ChannelCount)];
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

        Interlocked.Exchange(ref _settings, settings);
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
        if (frameCount == 0)
        {
            return 0;
        }

        var settings = Settings;
        var delayFrames = checked((int)(settings.DelayOffset.TotalSeconds * Format.SampleRate));
        var availableFrames = _buffer.AvailableFrames;
        var excess = Math.Max(0, availableFrames - delayFrames - frameCount - _reserveFrames);
        if (_previousDelayFrames != delayFrames)
        {
            // Reducing the offset must actually remove the accumulated delay.
            var skipped = _buffer.DiscardOldestFrames(Math.Min(excess, _previousDelayFrames - delayFrames));
            availableFrames -= skipped;
            excess -= skipped;
            _previousDelayFrames = delayFrames;
            _started = false;
            ResetDrift();
        }

        // After a stall, retain the configured delay, one block and 20 ms of jitter
        // cushion. Leave ordinary scheduling variation (up to 125 ms) untouched.
        if (excess > Math.Max(frameCount, Format.SampleRate / 8))
        {
            availableFrames -= _buffer.DiscardOldestFrames(excess - Format.SampleRate / 50);
            ResetDrift();
        }

        if (!_started && availableFrames < delayFrames + frameCount + _reserveFrames)
        {
            destination.Clear();
            return destination.Length;
        }

        _started = true;
        var readableFrames = Math.Max(0, availableFrames - delayFrames);
        var framesToRead = Math.Min(frameCount, readableFrames);
        var samplesToRead = framesToRead * Format.ChannelCount;
        if (_driftBlock != null && framesToRead == frameCount && frameCount >= 4 &&
            frameCount < _driftBlock.Length / Format.ChannelCount &&
            AdjustForDrift(destination, frameCount, readableFrames))
        {
            // The interpolator produced a complete device block.
            samplesToRead = destination.Length;
        }
        else if (samplesToRead > 0)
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
            if (_reserveFrames > 0) _started = false;
            ResetDrift();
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

    private void ResetDrift()
    {
        _smoothedError = 0;
        _correction = 0;
    }

    private bool AdjustForDrift(Span<float> output, int frames, int readable)
    {
        // Compare the post-read queue with the reserve, excluding the user's delay.
        // Smooth over ~1 second. Ignore normal callback jitter within 8 ms.
        var rate = Format.SampleRate;
        var error = readable - frames - _reserveFrames;
        _smoothedError += (error - _smoothedError) * frames / rate;
        var beyondBand = Math.Abs(_smoothedError) - rate * 0.008;
        if (beyondBand <= 0)
        {
            _correction = 0;
            return false;
        }

        // Limit pitch change to 0.1%, with at most one frame per render block.
        _correction += Math.CopySign(Math.Min(1, frames * Math.Min(0.001, beyondBand / (rate * 2d))), _smoothedError);
        if (Math.Abs(_correction) < 1) return false;
        var adjustment = Math.Sign(_correction);
        var inputFrames = frames + adjustment;
        if (readable < inputFrames) return false;
        _correction -= adjustment;

        // Single consumer. The producer can only increase the available frame count.
        var channels = Format.ChannelCount;
        var source = _driftBlock.AsSpan(0, inputFrames * channels);
        _buffer.TryRead(MemoryMarshal.AsBytes(source));
        for (var i = 0; i < frames; i++)
        {
            var position = i * (inputFrames - 1d) / (frames - 1);
            var index = Math.Min((int)position, inputFrames - 2);
            var t = (float)(position - index);
            for (var c = 0; c < channels; c++)
            {
                // Cubic interpolation, with a common phase for both stereo channels.
                var a = source[Math.Max(0, index - 1) * channels + c];
                var b = source[index * channels + c];
                var d = source[(index + 1) * channels + c];
                var e = source[Math.Min(inputFrames - 1, index + 2) * channels + c];
                output[i * channels + c] = b + 0.5f * t * (d - a +
                    t * (2 * a - 5 * b + 4 * d - e + t * (3 * (b - d) + e - a)));
            }
        }
        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _buffer.Dispose();
        }
    }
}
