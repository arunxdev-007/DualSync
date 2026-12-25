namespace DualSync.Audio;

public enum AudioSampleEncoding
{
    SignedPcm,
    IeeeFloat
}

/// <summary>
/// Describes interleaved PCM audio data without exposing NAudio types across the audio boundary.
/// </summary>
public sealed record AudioFormat
{
    public AudioFormat(
        int sampleRate,
        int channelCount,
        int bitsPerSample,
        AudioSampleEncoding encoding)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channelCount);

        if (bitsPerSample <= 0 || bitsPerSample % 8 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
        }

        if (!Enum.IsDefined(encoding))
        {
            throw new ArgumentOutOfRangeException(nameof(encoding));
        }

        if (encoding == AudioSampleEncoding.IeeeFloat && bitsPerSample is not (32 or 64))
        {
            throw new ArgumentOutOfRangeException(
                nameof(bitsPerSample),
                "IEEE float audio must use 32-bit or 64-bit samples.");
        }

        SampleRate = sampleRate;
        ChannelCount = channelCount;
        BitsPerSample = bitsPerSample;
        Encoding = encoding;
    }

    public static AudioFormat NormalizedLoopback { get; } =
        new(sampleRate: 48_000, channelCount: 2, bitsPerSample: 32, AudioSampleEncoding.IeeeFloat);

    public int SampleRate { get; }

    public int ChannelCount { get; }

    public int BitsPerSample { get; }

    public AudioSampleEncoding Encoding { get; }

    public int BytesPerSample => BitsPerSample / 8;

    public int BytesPerFrame => checked(BytesPerSample * ChannelCount);

    public int BytesPerSecond => checked(BytesPerFrame * SampleRate);
}
