using DualSync.Audio;

namespace DualSync.Audio.Tests;

public sealed class AudioFormatTests
{
    [Fact]
    public void RejectsInvalidAndIncompleteFormatDescriptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioFormat(0, 2, 32, AudioSampleEncoding.IeeeFloat));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioFormat(48_000, 0, 32, AudioSampleEncoding.IeeeFloat));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioFormat(48_000, 2, 12, AudioSampleEncoding.SignedPcm));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioFormat(48_000, 2, 16, AudioSampleEncoding.IeeeFloat));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioFormat(48_000, 2, 32, (AudioSampleEncoding)99));
    }
}
