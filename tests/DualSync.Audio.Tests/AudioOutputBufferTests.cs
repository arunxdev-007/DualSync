using DualSync.Audio;
using DualSync.Core;

namespace DualSync.Audio.Tests;

public sealed class AudioOutputBufferTests
{
    private static readonly float[] QuieterExpected = [1f, -1f, 0.25f, -0.25f];

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(0)]
    public void CorrectsSustainedClockSkewWithoutChangingManualOffset(int direction)
    {
        const int delay = 5280; // 110 ms
        const int reserve = 1440;
        using var output = new AudioOutputBuffer(AudioFormat.NormalizedLoopback,
            new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(110)), 30, stabilizeDelay: true);
        var input = new float[2 * 481];
        for (int i = 0; i < input.Length; i += 2)
        {
            input[i] = 0.25f;
            input[i + 1] = -0.25f;
        }
        for (int i = 0; i < 14; i++) Assert.True(output.TryWriteSamples(input.AsSpan(0, 960)));
        var block = new float[960];
        // Two minutes per direction, one extra or missing frame every five blocks.
        for (int i = 0; i < 12000; ++i)
        {
            int frames = 480 + (i % 5 == 4 ? direction : 0);
            Assert.True(output.TryWriteSamples(input.AsSpan(0, frames * 2)));
            output.Read(block);
            Assert.Equal(0.25f, block[486]);
            Assert.Equal(-0.25f, block[487]);
        }
        Assert.InRange(output.BufferedFrames - delay - reserve, -480, 480);
        if (direction == 0) Assert.Equal(delay + reserve, output.BufferedFrames);
        Assert.Equal(0, output.DroppedFrames);
        Assert.Equal(0, output.UnderrunFrames);
    }

    [Fact]
    public void ReserveAbsorbsLatePacketsWithoutInsertingGaps()
    {
        using var output = new AudioOutputBuffer(AudioFormat.NormalizedLoopback, new AudioOutputSettings(), 30);
        var packet = Enumerable.Repeat(0.25f, 480 * 2).ToArray();
        var block = new float[packet.Length];
        for (var i = 0; i < 3; ++i)
        {
            Assert.True(output.TryWriteSamples(packet));
            output.Read(block);
            Assert.Equal(0f, block[0]);
        }
        Assert.True(output.TryWriteSamples(packet));
        for (var i = 0; i < 4; ++i)
        {
            output.Read(block);
            Assert.Equal(packet, block);
        }
        Assert.Equal(0, output.UnderrunFrames);
        Assert.Equal(0, output.DroppedFrames);
    }

    [Fact]
    public void ResetDelayPlaysFreshStereoBlockAndCountsSkippedFramesOnce()
    {
        using var output = new AudioOutputBuffer(AudioFormat.NormalizedLoopback,
            new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(200)));
        var block = new float[480 * 2];
        Assert.True(output.TryWriteSamples(new float[(9600 + 480) * 2]));
        output.Read(block);
        Assert.Equal(9600, output.BufferedFrames);
        output.UpdateSettings(new AudioOutputSettings());
        var fresh = new float[block.Length];
        fresh[0] = 0.25f;
        fresh[1] = -0.5f;
        Assert.True(output.TryWriteSamples(fresh));
        output.Read([]);
        Assert.Equal(0, output.DroppedFrames);
        output.Read(block);
        Assert.Equal(fresh, block);
        Assert.Equal(0, output.BufferedFrames);
        Assert.Equal(9600, output.DroppedFrames);
        Assert.Equal(0, output.UnderrunFrames);
    }

    [Theory]
    [InlineData(440, 0, 410)]
    [InlineData(440, 200, 210)]
    [InlineData(440, 400, 0)]
    [InlineData(50, 0, 0)]
    public void BoundsBacklogWhilePreservingDelayAndNormalLookahead(int queuedMs, int delayMs, int skippedMs)
    {
        using var output = new AudioOutputBuffer(AudioFormat.NormalizedLoopback,
            new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(delayMs)));
        var packet = new float[queuedMs * 48 * 2];
        packet[skippedMs * 48 * 2] = 0.75f;
        Assert.True(output.TryWriteSamples(packet));
        var block = new float[480 * 2];
        output.Read(block);
        Assert.Equal(0.75f, block[0]);
        Assert.Equal(skippedMs * 48, output.DroppedFrames);
        Assert.Equal((queuedMs - skippedMs - 10) * 48, output.BufferedFrames);
        Assert.Equal(0, output.UnderrunFrames);
    }

    [Fact]
    public void AppliesVolumeMuteAndClippingIndependentlyPerOutput()
    {
        using var quieter = new AudioOutputBuffer(
            AudioFormat.NormalizedLoopback,
            new AudioOutputSettings(volume: 0.5));
        using var muted = new AudioOutputBuffer(
            AudioFormat.NormalizedLoopback,
            new AudioOutputSettings(volume: 1, isMuted: true));
        float[] packet = [2f, -2f, 0.5f, -0.5f];
        float[] quieterOutput = new float[4];
        float[] mutedOutput = new float[4];

        Assert.True(quieter.TryWriteSamples(packet));
        Assert.True(muted.TryWriteSamples(packet));
        Assert.Equal(4, quieter.Read(quieterOutput));
        Assert.Equal(4, muted.Read(mutedOutput));

        Assert.Equal(QuieterExpected, quieterOutput);
        Assert.All(mutedOutput, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void DelayOffsetKeepsQueuedFramesBehindPlaybackCursor()
    {
        var format = new AudioFormat(4, 2, 32, AudioSampleEncoding.IeeeFloat);
        using var output = new AudioOutputBuffer(
            format,
            new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(250)));
        float[] firstFrame = [0.1f, 0.2f];
        float[] secondFrame = [0.3f, 0.4f];
        float[] thirdFrame = [0.5f, 0.6f];
        float[] block = new float[2];

        Assert.True(output.TryWriteSamples(firstFrame));
        output.Read(block);
        Assert.All(block, sample => Assert.Equal(0f, sample));
        Assert.Equal(0, output.UnderrunFrames);

        Assert.True(output.TryWriteSamples(secondFrame));
        output.Read(block);
        Assert.Equal(firstFrame, block);
        Assert.Equal(1, output.BufferedFrames);

        Assert.True(output.TryWriteSamples(thirdFrame));
        output.Read(block);
        Assert.Equal(secondFrame, block);
        Assert.Equal(1, output.BufferedFrames);
    }

    [Fact]
    public void CountsUnderrunsAfterPlaybackHasStartedAndUpdatesSettingsSafely()
    {
        var format = new AudioFormat(4, 2, 32, AudioSampleEncoding.IeeeFloat);
        using var output = new AudioOutputBuffer(format, new AudioOutputSettings());
        float[] packet = [0.1f, 0.2f];
        float[] block = new float[2];

        Assert.True(output.TryWriteSamples(packet));
        output.Read(block);
        Assert.Equal(packet, block);

        output.Read(block);
        Assert.Equal(1, output.UnderrunFrames);

        output.UpdateSettings(new AudioOutputSettings(volume: 0.25));
        Assert.Equal(0.25, output.Settings.Volume);
    }

    [Fact]
    public void RejectsNonFloatOutputFormatsAndIncompleteReadFrames()
    {
        var pcm = new AudioFormat(48_000, 2, 16, AudioSampleEncoding.SignedPcm);
        Assert.Throws<ArgumentException>(() => new AudioOutputBuffer(pcm, new AudioOutputSettings()));

        using var output = new AudioOutputBuffer(
            AudioFormat.NormalizedLoopback,
            new AudioOutputSettings());
        Assert.Throws<ArgumentException>(() => output.Read(new float[3]));
    }
}
