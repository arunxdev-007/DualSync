using DualSync.Audio;
using DualSync.Core;

namespace DualSync.Audio.Tests;

public sealed class AudioOutputBufferTests
{
    private static readonly float[] QuieterExpected = [1f, -1f, 0.25f, -0.25f];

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
