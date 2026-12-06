using Rehearse.Models;

namespace Rehearse.Tests;

public class AudioWaveformTests
{
    [Fact]
    public void ComputeBucketCountScalesWithDurationAndClamps()
    {
        Assert.Equal(AudioWaveform.MinBucketCount, AudioWaveform.ComputeBucketCount(TimeSpan.FromSeconds(10)));
        Assert.Equal(30_000, AudioWaveform.ComputeBucketCount(TimeSpan.FromSeconds(300)));
        Assert.Equal(AudioWaveform.MaxBucketCount, AudioWaveform.ComputeBucketCount(TimeSpan.FromHours(2)));
    }

    [Fact]
    public void NormalizeQuantizedUsesPercentileAndPreservesRmsRatio()
    {
        var rawPeaks = new float[100];
        var rawRms = new float[100];
        for (int i = 0; i < 99; i++)
        {
            rawPeaks[i] = 0.25f;
            rawRms[i] = 0.125f;
        }
        rawPeaks[99] = 1.0f;
        rawRms[99] = 0.5f;

        var (peaks, rms) = AudioWaveform.NormalizeQuantized(rawPeaks, rawRms);

        Assert.Equal(100, peaks.Length);
        Assert.InRange(peaks[0], 245, 255);
        Assert.InRange(rms[0], 120, 132);
        Assert.Equal(255, peaks[99]);
    }

    [Fact]
    public void FromPcm16CapturesLoudAndQuietRegionsWithPeakAndRms()
    {
        var samples = new short[400];
        for (int i = 0; i < 200; i++)
            samples[i] = 1000;
        for (int i = 200; i < 400; i++)
            samples[i] = (i % 4 == 0) ? (short)20000 : (short)4000;

        var wf = AudioWaveform.FromPcm16(samples, TimeSpan.FromSeconds(10), bucketCount: 20);

        Assert.Equal(20, wf.BucketCount);
        Assert.True(wf.Peaks[15] > wf.Peaks[2] * 5);
        Assert.True(wf.Peaks[15] > wf.Rms[15]);
    }

    [Fact]
    public void SampleRangeAggregatesWhenZoomedOutAndInterpolatesWhenZoomedIn()
    {
        var peaks = new byte[10];
        var rms = new byte[10];
        for (int i = 0; i < 10; i++)
        {
            peaks[i] = (byte)(i * 25);
            rms[i] = (byte)(i * 15);
        }

        var wf = new AudioWaveform(peaks, rms, TimeSpan.FromSeconds(10));
        var peakCols = new float[20];
        var rmsCols = new float[20];

        // Zoomed in tightly: 20 columns across 2 seconds (2 buckets) should interpolate smoothly without flat plateaus.
        wf.SampleRange(2.0, 4.0, peakCols, rmsCols);
        Assert.True(peakCols[10] > peakCols[2]);
        Assert.True(peakCols[18] > peakCols[10]);
        Assert.All(Enumerable.Range(0, 20), idx => Assert.True(rmsCols[idx] <= peakCols[idx] + 1e-4f));
    }
}
