using Rehearse.Models;

namespace Rehearse.Tests;

public class AudioWaveformTests
{
    [Fact]
    public void NormalizePeaksUsesPercentileSoSingleSpikeDoesNotCrushTrack()
    {
        var raw = new float[100];
        for (int i = 0; i < 99; i++)
            raw[i] = 0.25f;
        raw[99] = 1.0f;

        var normalized = AudioWaveform.NormalizePeaks(raw);

        Assert.Equal(100, normalized.Length);
        Assert.InRange(normalized[0], 0.95f, 1.0f);
        Assert.Equal(1.0f, normalized[99]);
    }

    [Fact]
    public void FromPcm16CapturesLoudAndQuietRegionsAccurately()
    {
        var samples = new short[400];
        for (int i = 0; i < 200; i++)
            samples[i] = 1000;
        for (int i = 200; i < 400; i++)
            samples[i] = 20000;

        var wf = AudioWaveform.FromPcm16(samples, TimeSpan.FromSeconds(10), bucketCount: 20);

        Assert.Equal(20, wf.BucketCount);
        Assert.True(wf.Peaks[15] > wf.Peaks[2] * 5f);
    }

    [Fact]
    public void SampleRangeZoomsIntoTargetWindow()
    {
        var peaks = new float[100];
        for (int i = 50; i < 60; i++)
            peaks[i] = 0.8f;

        var wf = new AudioWaveform(peaks, TimeSpan.FromSeconds(100));
        var cols = new float[10];

        wf.SampleRange(50.0, 60.0, cols);
        Assert.All(cols, v => Assert.Equal(0.8f, v, precision: 4));

        wf.SampleRange(0.0, 40.0, cols);
        Assert.All(cols, v => Assert.Equal(0f, v, precision: 4));
    }
}
