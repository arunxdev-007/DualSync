using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSync.Platform.Windows;

namespace DualSync.Platform.Windows.Tests;

public sealed class PairedPlaybackTests
{
    [Theory]
    [InlineData(8, 0x63F)]
    [InlineData(6, 0x3F)]
    [InlineData(6, 0x60F)]
    public void PreservesFrontStereoLevelOnVirtualSurroundMix(int channels, int mask)
    {
        var native = new NAudio.Wave.WaveFormatExtensible(48000, 32, channels, mask);
        Assert.True(WindowsLoopbackCaptureFormats.UseNativeSurround(native));
        var source = new float[channels * 2];
        source[0] = 0.58f;
        source[1] = -0.46f;
        source[3] = 1f;
        source[channels + 2] = 0.5f;
        var result = new float[4];
        Assert.Equal(4, WindowsLoopbackCaptureFormats.Downmix(source, result, channels));
        Assert.Equal(source[0], result[0]);
        Assert.Equal(source[1], result[1]);
        Assert.Equal(0.35355f, result[2], 5);
        Assert.Equal(result[2], result[3]);
    }

    [Fact]
    public void HandlesSurroundPeaksAndRejectsUnsupportedLayouts()
    {
        Assert.False(WindowsLoopbackCaptureFormats.UseNativeSurround(
            new NAudio.Wave.WaveFormatExtensible(44100, 32, 8, 0x63F)));
        Assert.False(WindowsLoopbackCaptureFormats.UseNativeSurround(
            new NAudio.Wave.WaveFormatExtensible(48000, 32, 8, 0xFF)));
        var stereo = new float[2];
        WindowsLoopbackCaptureFormats.Downmix([1, -1, 0, 0, 1, -1, 1, -1], stereo, 8);
        Assert.Equal(1f, stereo[0]);
        Assert.Equal(-1f, stereo[1]);
        Assert.Throws<ArgumentException>(() => WindowsLoopbackCaptureFormats.Downmix([0], stereo, 8));
    }

    [Fact]
    public void WarmupLeavesAudioQueuedUntilCommonStart()
    {
        using var stream = new TimedStream(WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat(), 0);
        Assert.True(stream.Buffer.TryWriteFloatSamples([0.25f, -0.25f]));
        stream.Buffer.Complete();
        var packet = new byte[480 * 8];
        for (var i = 0; i < 75; i++)
        {
            Assert.False(stream.WarmedUp);
            Assert.Equal(packet.Length, stream.ReadAt(packet, 1));
        }
        Assert.True(stream.WarmedUp);
        Assert.Equal(1, stream.Buffer.AvailableFrames);
        stream.Arm(Stopwatch.Frequency);
        Assert.Equal(8, stream.ReadAt(packet, Stopwatch.Frequency));
        Assert.Equal(0, stream.Buffer.AvailableFrames);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(150)]
    [InlineData(1000)]
    public void DelaysByWholeStereoFramesAndDrains(int delay)
    {
        using var stream = new TimedStream(WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat(), delay);
        float[] sample = [0.25f, -0.5f];
        Assert.True(stream.Buffer.TryWriteFloatSamples(sample));
        stream.Buffer.Complete();
        var block = new byte[480 * 8];
        Array.Fill(block, (byte)1);
        Assert.Equal(block.Length, stream.ReadAt(block, 0));
        Assert.All(block, value => Assert.Equal(0, value));
        stream.Arm(Stopwatch.Frequency);
        var data = new byte[48 * delay * 8 + 8];
        Assert.Equal(data.Length, stream.ReadAt(data, Stopwatch.Frequency));
        Assert.True(data.AsSpan(0, data.Length - 8).IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(sample, MemoryMarshal.Cast<byte, float>(data.AsSpan(^8)).ToArray());
        Assert.Equal(0, stream.Read(block));
        Assert.False(stream.Starved);
    }

    [Fact]
    public void PulsesAreFiniteQuietAndSeparatedBySilence()
    {
        var tones = new LatencyPulses();
        var data = new float[86400 * 2];
        Assert.Equal(data.Length * 4, tones.Read(MemoryMarshal.AsBytes(data.AsSpan())));
        Assert.Equal(0, tones.Read(new byte[8]));
        for (var i = 0; i < 3; i++)
        {
            var segment = data.AsSpan(i * 57600, 57600);
            Assert.True(segment[..28800].IndexOfAnyExcept(0f) >= 0);
            Assert.True(segment[28800..].IndexOfAnyExcept(0f) < 0);
        }
        Assert.True(data.All(value => Math.Abs(value) <= 0.015f));
    }

    [Fact]
    public async Task CancelBeforeOpeningDevices()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PairedPlayback.PlayAsync("primary", "extra", 50, null, new CancellationToken(true)));
    }
}
