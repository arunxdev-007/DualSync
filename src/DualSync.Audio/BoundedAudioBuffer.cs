using System.Runtime.InteropServices;

namespace DualSync.Audio;

/// <summary>
/// Preallocated single-producer/single-consumer byte ring for complete interleaved audio frames.
/// A full buffer rejects the newest packet and records its frame count instead of blocking or
/// overwriting samples that the consumer has not read yet. Callers must use exactly one producer
/// and one consumer; writes never wait for available capacity.
/// </summary>
public sealed class BoundedAudioBuffer : IDisposable
{
    private readonly byte[] _storage;
    private readonly int _bytesPerFrame;
    private readonly SemaphoreSlim _readSignal = new(initialCount: 0);
    private long _writePosition;
    private long _readPosition;
    private long _droppedFrames;
    private int _completed;
    private int _signalPending;
    private int _activeWaiters;
    private int _disposed;
    private int _signalDisposed;

    public BoundedAudioBuffer(int capacityBytes, int bytesPerFrame)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacityBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerFrame);

        if (capacityBytes % bytesPerFrame != 0)
        {
            throw new ArgumentException(
                "Buffer capacity must contain a whole number of audio frames.",
                nameof(capacityBytes));
        }

        _storage = GC.AllocateUninitializedArray<byte>(capacityBytes);
        _bytesPerFrame = bytesPerFrame;
    }

    public int CapacityBytes => _storage.Length;

    public int BytesPerFrame => _bytesPerFrame;

    public int AvailableBytes
    {
        get
        {
            var available = Volatile.Read(ref _writePosition) - Volatile.Read(ref _readPosition);
            return checked((int)available);
        }
    }

    public int AvailableFrames => AvailableBytes / _bytesPerFrame;

    public long DroppedFrames => Volatile.Read(ref _droppedFrames);

    public bool IsCompleted => Volatile.Read(ref _completed) != 0;

    /// <summary>
    /// Copies one packet into the ring. The input must contain whole frames. This method does not
    /// wait for free space and is suitable for a capture callback.
    /// </summary>
    public bool TryWrite(ReadOnlySpan<byte> packet)
    {
        if (packet.Length == 0)
        {
            return !IsCompleted;
        }

        if (packet.Length % _bytesPerFrame != 0)
        {
            throw new ArgumentException("Audio packets must contain whole frames.", nameof(packet));
        }

        if (!TryReserveWrite(packet.Length, packet.Length / _bytesPerFrame, out var writePosition))
        {
            return false;
        }

        CopyIntoRing(packet, writePosition);
        CommitWrite(writePosition, packet.Length);
        return true;
    }

    /// <summary>
    /// Copies interleaved 32-bit float samples while replacing non-finite values with silence.
    /// The input must contain whole frames. The method does not wait for free space or allocate.
    /// </summary>
    public bool TryWriteFloatSamples(ReadOnlySpan<float> samples)
    {
        if (_bytesPerFrame % sizeof(float) != 0)
        {
            throw new InvalidOperationException("This buffer's frame size is not a whole number of float samples.");
        }

        var packetBytes = checked(samples.Length * sizeof(float));
        if (packetBytes % _bytesPerFrame != 0)
        {
            throw new ArgumentException("Audio samples must contain whole frames.", nameof(samples));
        }

        if (packetBytes == 0)
        {
            return !IsCompleted;
        }

        if (!TryReserveWrite(packetBytes, packetBytes / _bytesPerFrame, out var writePosition))
        {
            return false;
        }

        var start = (int)(writePosition % _storage.Length);
        var firstByteLength = Math.Min(packetBytes, _storage.Length - start);
        var firstSampleCount = firstByteLength / sizeof(float);
        CopyFiniteSamples(samples[..firstSampleCount], MemoryMarshal.Cast<byte, float>(
            _storage.AsSpan(start, firstByteLength)));

        var remainingSamples = samples[firstSampleCount..];
        if (!remainingSamples.IsEmpty)
        {
            CopyFiniteSamples(remainingSamples, MemoryMarshal.Cast<byte, float>(
                _storage.AsSpan(0, packetBytes - firstByteLength)));
        }

        CommitWrite(writePosition, packetBytes);
        return true;
    }

    /// <summary>Writes complete silent frames without allocating or waiting for free space.</summary>
    public bool TryWriteSilenceFrames(int frameCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);
        if (frameCount == 0)
        {
            return !IsCompleted;
        }

        var packetBytes = checked(frameCount * _bytesPerFrame);
        if (!TryReserveWrite(packetBytes, frameCount, out var writePosition))
        {
            return false;
        }

        var start = (int)(writePosition % _storage.Length);
        var firstByteLength = Math.Min(packetBytes, _storage.Length - start);
        _storage.AsSpan(start, firstByteLength).Clear();
        _storage.AsSpan(0, packetBytes - firstByteLength).Clear();
        CommitWrite(writePosition, packetBytes);
        return true;
    }

    /// <summary>Consumer only. Advance by complete frames without copying or waiting.</summary>
    internal int DiscardOldestFrames(int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        var read = Volatile.Read(ref _readPosition);
        var available = (Volatile.Read(ref _writePosition) - read) / _bytesPerFrame;
        var skipped = (int)Math.Min(count, available);
        Volatile.Write(ref _readPosition, read + skipped * _bytesPerFrame);
        Interlocked.Add(ref _droppedFrames, skipped);
        return skipped;
    }

    /// <summary>Copies available complete frames into the destination without waiting.</summary>
    public int TryRead(Span<byte> destination)
    {
        if (destination.Length % _bytesPerFrame != 0)
        {
            throw new ArgumentException("Read buffers must contain whole frames.", nameof(destination));
        }

        var readPosition = Volatile.Read(ref _readPosition);
        var writePosition = Volatile.Read(ref _writePosition);
        var availableBytes = writePosition - readPosition;
        var bytesToRead = (int)Math.Min(availableBytes, destination.Length);
        bytesToRead -= bytesToRead % _bytesPerFrame;

        if (bytesToRead == 0)
        {
            return 0;
        }

        CopyFromRing(destination[..bytesToRead], readPosition);
        Volatile.Write(ref _readPosition, readPosition + bytesToRead);
        return bytesToRead;
    }

    public async ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _activeWaiters);
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return AvailableBytes > 0;
            }

            while (true)
            {
                if (AvailableBytes > 0)
                {
                    return true;
                }

                if (IsCompleted)
                {
                    return false;
                }

                Interlocked.Exchange(ref _signalPending, 0);
                if (AvailableBytes > 0 || IsCompleted)
                {
                    continue;
                }

                await _readSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activeWaiters);
            DisposeSignalIfUnused();
        }
    }

    public void Complete()
    {
        if (Interlocked.Exchange(ref _completed, 1) == 0)
        {
            SignalReader();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Complete();
        }

        DisposeSignalIfUnused();
    }

    private void SignalReader()
    {
        if (Interlocked.Exchange(ref _signalPending, 1) == 0)
        {
            try
            {
                _readSignal.Release();
            }
            catch (ObjectDisposedException)
            {
                // A producer can race shutdown after its completion check. The packet is dropped.
            }
        }
    }

    private bool TryReserveWrite(int packetBytes, int packetFrames, out long writePosition)
    {
        writePosition = 0;
        if (IsCompleted)
        {
            return false;
        }

        var currentWritePosition = Volatile.Read(ref _writePosition);
        var readPosition = Volatile.Read(ref _readPosition);
        var usedBytes = currentWritePosition - readPosition;
        if (packetBytes > _storage.Length - usedBytes)
        {
            Interlocked.Add(ref _droppedFrames, packetFrames);
            return false;
        }

        writePosition = currentWritePosition;
        return true;
    }

    private void CommitWrite(long writePosition, int packetBytes)
    {
        Volatile.Write(ref _writePosition, writePosition + packetBytes);
        SignalReader();
    }

    private static void CopyFiniteSamples(ReadOnlySpan<float> source, Span<float> destination)
    {
        for (var index = 0; index < source.Length; index++)
        {
            var sample = source[index];
            destination[index] = float.IsFinite(sample) ? sample : 0f;
        }
    }

    private void DisposeSignalIfUnused()
    {
        if (Volatile.Read(ref _disposed) != 0 &&
            Volatile.Read(ref _activeWaiters) == 0 &&
            Interlocked.Exchange(ref _signalDisposed, 1) == 0)
        {
            _readSignal.Dispose();
        }
    }

    private void CopyIntoRing(ReadOnlySpan<byte> source, long position)
    {
        var start = (int)(position % _storage.Length);
        var firstLength = Math.Min(source.Length, _storage.Length - start);
        source[..firstLength].CopyTo(_storage.AsSpan(start, firstLength));
        source[firstLength..].CopyTo(_storage.AsSpan(0, source.Length - firstLength));
    }

    private void CopyFromRing(Span<byte> destination, long position)
    {
        var start = (int)(position % _storage.Length);
        var firstLength = Math.Min(destination.Length, _storage.Length - start);
        _storage.AsSpan(start, firstLength).CopyTo(destination[..firstLength]);
        _storage.AsSpan(0, destination.Length - firstLength).CopyTo(destination[firstLength..]);
    }
}
