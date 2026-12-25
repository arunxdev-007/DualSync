namespace DualSync.Core;

/// <summary>
/// Stores user-configured playback settings for one additional output.
/// </summary>
public sealed record AudioOutputSettings
{
    public static TimeSpan MaximumDelayOffset { get; } = TimeSpan.FromSeconds(5);

    public AudioOutputSettings(
        double volume = 1.0,
        bool isMuted = false,
        TimeSpan delayOffset = default)
    {
        if (!double.IsFinite(volume) || volume is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(volume),
                volume,
                "Volume must be a finite value from 0.0 to 1.0.");
        }

        if (delayOffset < TimeSpan.Zero || delayOffset > MaximumDelayOffset)
        {
            throw new ArgumentOutOfRangeException(
                nameof(delayOffset),
                delayOffset,
                $"Delay offset must be from zero to {MaximumDelayOffset.TotalSeconds:0} seconds.");
        }

        Volume = volume;
        IsMuted = isMuted;
        DelayOffset = delayOffset;
    }

    public double Volume { get; }

    public bool IsMuted { get; }

    /// <summary>
    /// Gets the user-configured delay added to this output, not a measured latency.
    /// </summary>
    public TimeSpan DelayOffset { get; }
}
