using DualSync.Core;

namespace DualSync.Core.Tests;

public sealed class AudioOutputSettingsTests
{
    [Fact]
    public void DefaultsToAudibleOutputWithNoAdditionalDelay()
    {
        var settings = new AudioOutputSettings();

        Assert.Equal(1.0, settings.Volume);
        Assert.False(settings.IsMuted);
        Assert.Equal(TimeSpan.Zero, settings.DelayOffset);
    }

    [Fact]
    public void PreservesConfiguredVolumeMuteAndDelayOffset()
    {
        var delayOffset = TimeSpan.FromMilliseconds(125);

        var settings = new AudioOutputSettings(0.65, true, delayOffset);

        Assert.Equal(0.65, settings.Volume);
        Assert.True(settings.IsMuted);
        Assert.Equal(delayOffset, settings.DelayOffset);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void RejectsVolumeOutsideFiniteUnitInterval(double volume)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioOutputSettings(volume));
    }

    [Fact]
    public void RejectsNegativeDelayOffset()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(-1)));
    }

    [Fact]
    public void RejectsDelayBeyondSupportedCorrectionRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioOutputSettings(delayOffset: AudioOutputSettings.MaximumDelayOffset + TimeSpan.FromTicks(1)));
    }
}
