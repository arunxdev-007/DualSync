using System.Buffers.Binary;
using System.Runtime.InteropServices;
using DualSync.Audio;

namespace DualSync.Audio.Tests;

public sealed class BoundedAudioBufferTests
{
    private static readonly int[] FirstReadExpected = [1, 2];
    private static readonly int[] SecondReadExpected = [3, 4, 5, 6];
    private static readonly int[] RemainderExpected = [3];

    [Fact]
    public void NormalizedLoopbackFormatIsFloatStereoAtFortyEightKilohertz()
    {
        var format = AudioFormat.NormalizedLoopback;

        Assert.Equal(48_000, format.SampleRate);
        Assert.Equal(2, format.ChannelCount);
        Assert.Equal(32, format.BitsPerSample);
        Assert.Equal(AudioSampleEncoding.IeeeFloat, format.Encoding);
        Assert.Equal(8, format.BytesPerFrame);
    }

    [Fact]
    public void PreservesFifoOrderWhenTheRingWraps()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: sizeof(int));

        Assert.True(buffer.TryWrite(Encode(1, 2, 3)));
        Span<byte> firstRead = stackalloc byte[8];
        Assert.Equal(firstRead.Length, buffer.TryRead(firstRead));
        Assert.Equal(FirstReadExpected, Decode(firstRead));

        Assert.True(buffer.TryWrite(Encode(4, 5, 6)));
        Span<byte> secondRead = stackalloc byte[16];
        Assert.Equal(secondRead.Length, buffer.TryRead(secondRead));
        Assert.Equal(SecondReadExpected, Decode(secondRead));
    }

    [Fact]
    public void EmptyBufferReturnsNoData()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: sizeof(int));
        Span<byte> destination = stackalloc byte[8];

        Assert.Equal(0, buffer.TryRead(destination));
        Assert.Equal(0, buffer.AvailableBytes);
        Assert.Equal(0, buffer.AvailableFrames);
    }

    [Fact]
    public void PartialReadLeavesUnreadFramesAvailable()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: sizeof(int));
        Assert.True(buffer.TryWrite(Encode(1, 2, 3)));

        Span<byte> first = stackalloc byte[8];
        Assert.Equal(first.Length, buffer.TryRead(first));
        Assert.Equal(FirstReadExpected, Decode(first));
        Assert.Equal(1, buffer.AvailableFrames);

        Span<byte> remainder = stackalloc byte[4];
        Assert.Equal(remainder.Length, buffer.TryRead(remainder));
        Assert.Equal(RemainderExpected, Decode(remainder));
        Assert.Equal(0, buffer.AvailableFrames);
    }

    [Fact]
    public void AcceptsExactCapacityAndRejectsNextPacketWithoutWaiting()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 8, bytesPerFrame: sizeof(int));
        Assert.True(buffer.TryWrite(Encode(1, 2)));

        // TryWrite is synchronous and never waits for capacity to become available.
        Assert.False(buffer.TryWrite(Encode(3)));
        Assert.Equal(1, buffer.DroppedFrames);

        Span<byte> retained = stackalloc byte[8];
        Assert.Equal(retained.Length, buffer.TryRead(retained));
        Assert.Equal(FirstReadExpected, Decode(retained));
    }

    [Fact]
    public void RejectsNewestPacketWhenCapacityIsFullAndCountsDroppedFrames()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 8, bytesPerFrame: sizeof(int));

        Assert.True(buffer.TryWrite(Encode(1, 2)));
        Assert.False(buffer.TryWrite(Encode(3, 4)));

        Assert.Equal(2, buffer.DroppedFrames);
        Assert.Equal(2, buffer.AvailableFrames);
    }

    [Fact]
    public async Task RepeatedCompletionAndDisposalAreSafeAndWakeReader()
    {
        var buffer = new BoundedAudioBuffer(capacityBytes: 8, bytesPerFrame: sizeof(int));
        var waitingReader = buffer.WaitToReadAsync(TestContext.Current.CancellationToken).AsTask();

        buffer.Complete();
        buffer.Complete();
        buffer.Dispose();
        buffer.Dispose();

        Assert.False(await waitingReader.WaitAsync(
            TimeSpan.FromSeconds(1),
            TestContext.Current.CancellationToken));
        Assert.True(buffer.IsCompleted);
        Assert.False(buffer.TryWrite(Encode(1)));
    }

    [Fact]
    public void ProducerWritePathDoesNotAllocateAfterWarmup()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: 2 * sizeof(float));
        float[] packet = [0.25f, -0.25f];
        var destination = new byte[2 * sizeof(float)];

        for (var index = 0; index < 32; index++)
        {
            Assert.True(buffer.TryWriteFloatSamples(packet));
            Assert.Equal(destination.Length, buffer.TryRead(destination));
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 1_000; index++)
        {
            buffer.TryWriteFloatSamples(packet);
            buffer.TryRead(destination);
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0, allocatedBytes);
    }

    [Fact]
    public void RejectsPacketsThatSplitAudioFrames()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 8, bytesPerFrame: sizeof(int));

        Assert.Throws<ArgumentException>(() => buffer.TryWrite(new byte[3]));
        Assert.Throws<ArgumentException>(() => buffer.TryRead(new byte[3]));
    }

    [Fact]
    public void FloatWritesConvertNonFiniteSamplesToSilenceWithoutChangingFiniteSamples()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: 2 * sizeof(float));
        float[] input = [0.25f, float.NaN, float.PositiveInfinity, -0.5f];
        Span<byte> bytes = stackalloc byte[16];

        Assert.True(buffer.TryWriteFloatSamples(input));
        Assert.Equal(bytes.Length, buffer.TryRead(bytes));

        var samples = MemoryMarshal.Cast<byte, float>(bytes);
        Assert.Equal(0.25f, samples[0]);
        Assert.Equal(0f, samples[1]);
        Assert.Equal(0f, samples[2]);
        Assert.Equal(-0.5f, samples[3]);
        Assert.All(samples.ToArray(), sample => Assert.True(float.IsFinite(sample)));
    }

    [Fact]
    public void FloatAndSilenceWritesRejectIncompleteFrames()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 16, bytesPerFrame: 2 * sizeof(float));

        Assert.Throws<ArgumentException>(() => buffer.TryWriteFloatSamples(new float[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.TryWriteSilenceFrames(-1));

        Assert.True(buffer.TryWriteSilenceFrames(1));
        Span<byte> frame = stackalloc byte[2 * sizeof(float)];
        Assert.Equal(frame.Length, buffer.TryRead(frame));
        Assert.All(frame.ToArray(), value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public async Task CompletionWakesWaitingReaderAndRejectsFurtherWrites()
    {
        using var buffer = new BoundedAudioBuffer(capacityBytes: 8, bytesPerFrame: sizeof(int));
        var waitingReader = buffer.WaitToReadAsync(TestContext.Current.CancellationToken).AsTask();

        buffer.Complete();

        Assert.False(await waitingReader.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        Assert.False(buffer.TryWrite(Encode(1)));
    }

    [Fact]
    public async Task SingleProducerAndConsumerPreserveFrameOrderAndAccountForDropsUnderContention()
    {
        const int frameCount = 40_000;
        using var buffer = new BoundedAudioBuffer(capacityBytes: 256 * sizeof(int), bytesPerFrame: sizeof(int));
        var producer = Task.Run(() =>
        {
            var packet = new byte[sizeof(int)];
            for (var expected = 0; expected < frameCount; expected++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(packet, expected);
                buffer.TryWrite(packet);
            }

            buffer.Complete();
        }, TestContext.Current.CancellationToken);

        var consumer = Task.Run(async () =>
        {
            var packet = new byte[sizeof(int)];
            var previous = -1;
            var received = 0;
            while (true)
            {
                if (buffer.TryRead(packet) == 0)
                {
                    if (!await buffer.WaitToReadAsync(TestContext.Current.CancellationToken))
                    {
                        break;
                    }

                    continue;
                }

                var frame = BinaryPrimitives.ReadInt32LittleEndian(packet);
                Assert.True(frame > previous, $"Frame order regressed from {previous} to {frame}.");
                previous = frame;
                received++;
            }

            return received;
        }, TestContext.Current.CancellationToken);

        await producer.WaitAsync(
            TimeSpan.FromSeconds(10),
            TestContext.Current.CancellationToken);
        var receivedFrames = await consumer.WaitAsync(
            TimeSpan.FromSeconds(10),
            TestContext.Current.CancellationToken);
        Assert.Equal((long)frameCount, receivedFrames + buffer.DroppedFrames);
        Assert.Equal(0, buffer.AvailableFrames);
    }

    private static byte[] Encode(params int[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(int)];
        for (var index = 0; index < samples.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(index * sizeof(int)), samples[index]);
        }

        return bytes;
    }

    private static int[] Decode(ReadOnlySpan<byte> bytes)
    {
        var result = new int[bytes.Length / sizeof(int)];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(index * sizeof(int))..]);
        }

        return result;
    }
}
