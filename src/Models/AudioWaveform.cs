namespace Rehearse.Models;

/// <summary>
/// Normalized audio amplitude peaks and RMS energy for one video, sampled into compact 1-byte
/// time buckets (~100 buckets/sec) so the timeline renders a crisp dual-layer DAW waveform at
/// any zoom level with minimal disk/memory footprint and zero per-frame allocations.
/// </summary>
public sealed class AudioWaveform
{
    public const int BucketsPerSecond = 100;
    public const int MinBucketCount = 2400;
    public const int MaxBucketCount = 120_000;

    private readonly byte[] _peaks;
    private readonly byte[] _rms;

    public TimeSpan Duration { get; }
    public int BucketCount => _peaks.Length;
    public ReadOnlySpan<byte> Peaks => _peaks;
    public ReadOnlySpan<byte> Rms => _rms;

    public AudioWaveform(byte[] peaks, byte[] rms, TimeSpan duration)
    {
        _peaks = peaks ?? throw new ArgumentNullException(nameof(peaks));
        _rms = rms ?? throw new ArgumentNullException(nameof(rms));
        if (_peaks.Length != _rms.Length)
            throw new ArgumentException("Peak and RMS arrays must have the same length.");

        Duration = duration;
    }

    public static int ComputeBucketCount(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return MinBucketCount;

        var target = (int)Math.Ceiling(duration.TotalSeconds * BucketsPerSecond);
        return Math.Clamp(target, MinBucketCount, MaxBucketCount);
    }

    /// <summary>
    /// Normalizes raw peak and RMS arrays together against the 98th-percentile peak so a single
    /// loud transient does not flatten the rest of the track while preserving the true RMS-to-peak ratio.
    /// </summary>
    public static (byte[] Peaks, byte[] Rms) NormalizeQuantized(float[] rawPeaks, float[] rawRms)
    {
        if (rawPeaks.Length == 0)
            return ([], []);

        var nonZero = new List<float>(rawPeaks.Length);
        for (int i = 0; i < rawPeaks.Length; i++)
        {
            if (rawPeaks[i] > 0f)
                nonZero.Add(rawPeaks[i]);
        }

        if (nonZero.Count == 0)
            return (new byte[rawPeaks.Length], new byte[rawPeaks.Length]);

        nonZero.Sort();
        var refIndex = Math.Clamp((int)Math.Floor((nonZero.Count - 1) * 0.98), 0, nonZero.Count - 1);
        var referencePeak = nonZero[refIndex];
        if (referencePeak <= 1e-6f)
            referencePeak = nonZero[^1];

        var peaks = new byte[rawPeaks.Length];
        var rms = new byte[rawPeaks.Length];
        var invRef = 1f / referencePeak;

        for (int i = 0; i < rawPeaks.Length; i++)
        {
            var p = Math.Clamp(rawPeaks[i] * invRef, 0f, 1f);
            var r = Math.Clamp(rawRms[i] * invRef, 0f, p);
            peaks[i] = (byte)Math.Round(p * 255f);
            rms[i] = (byte)Math.Round(r * 255f);
        }

        return (peaks, rms);
    }

    /// <summary>
    /// Builds a normalized Peak + RMS waveform directly from signed 16-bit mono PCM samples.
    /// </summary>
    public static AudioWaveform FromPcm16(ReadOnlySpan<short> samples, TimeSpan duration, int? bucketCount = null)
    {
        if (samples.IsEmpty || duration <= TimeSpan.Zero)
            return new AudioWaveform([], [], duration);

        var count = Math.Min(bucketCount ?? ComputeBucketCount(duration), samples.Length);
        if (count <= 0)
            return new AudioWaveform([], [], duration);

        var rawPeaks = new float[count];
        var sumSquares = new double[count];
        var sampleCounts = new int[count];

        for (int i = 0; i < samples.Length; i++)
        {
            var bucket = (int)((long)i * count / samples.Length);
            if (bucket >= count)
                bucket = count - 1;

            var abs = Math.Abs((int)samples[i]) / 32768f;
            if (abs > rawPeaks[bucket])
                rawPeaks[bucket] = abs;

            sumSquares[bucket] += abs * (double)abs;
            sampleCounts[bucket]++;
        }

        var rawRms = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (sampleCounts[i] > 0)
                rawRms[i] = (float)Math.Sqrt(sumSquares[i] / sampleCounts[i]);
        }

        var (peaks, rms) = NormalizeQuantized(rawPeaks, rawRms);
        return new AudioWaveform(peaks, rms, duration);
    }

    /// <summary>
    /// Resamples the visible time window [<paramref name="startSeconds"/>, <paramref name="endSeconds"/>]
    /// into Peak and RMS column buffers. Uses max-peak / mean-RMS aggregation when zoomed out and
    /// linear interpolation between adjacent buckets when zoomed in past bucket resolution.
    /// </summary>
    public void SampleRange(
        double startSeconds,
        double endSeconds,
        Span<float> peakDest,
        Span<float> rmsDest)
    {
        if (peakDest.IsEmpty)
            return;

        peakDest.Clear();
        rmsDest.Clear();

        var totalSec = Duration.TotalSeconds;
        var count = _peaks.Length;
        if (count == 0 || totalSec <= 0 || endSeconds <= startSeconds)
            return;

        var cols = Math.Min(peakDest.Length, rmsDest.Length);
        var spanSec = endSeconds - startSeconds;
        var bucketsPerSec = count / totalSec;
        var bucketsPerCol = (spanSec / cols) * bucketsPerSec;
        const float inv255 = 1f / 255f;

        if (bucketsPerCol < 1.0 && count > 1)
        {
            // Zoomed in past native bucket resolution: linearly interpolate for smooth curves.
            for (int col = 0; col < cols; col++)
            {
                var t = startSeconds + ((col + 0.5) / cols) * spanSec;
                if (t < 0 || t > totalSec)
                    continue;

                var pos = Math.Clamp(t * bucketsPerSec - 0.5, 0.0, count - 1.0);
                var i0 = (int)Math.Floor(pos);
                var i1 = Math.Min(count - 1, i0 + 1);
                var frac = (float)(pos - i0);

                var p = (_peaks[i0] + (_peaks[i1] - _peaks[i0]) * frac) * inv255;
                var r = (_rms[i0] + (_rms[i1] - _rms[i0]) * frac) * inv255;
                peakDest[col] = p;
                rmsDest[col] = Math.Min(r, p);
            }

            return;
        }

        for (int col = 0; col < cols; col++)
        {
            var t0 = startSeconds + (col / (double)cols) * spanSec;
            var t1 = startSeconds + ((col + 1) / (double)cols) * spanSec;

            if (t1 <= 0 || t0 >= totalSec)
                continue;

            var b0 = Math.Clamp((int)Math.Floor(t0 * bucketsPerSec), 0, count - 1);
            var b1 = Math.Clamp((int)Math.Ceiling(t1 * bucketsPerSec) - 1, b0, count - 1);

            byte maxPeak = 0;
            int rmsSum = 0;
            int n = b1 - b0 + 1;
            for (int b = b0; b <= b1; b++)
            {
                if (_peaks[b] > maxPeak)
                    maxPeak = _peaks[b];

                rmsSum += _rms[b];
            }

            var p = maxPeak * inv255;
            var r = (rmsSum / (float)n) * inv255;
            peakDest[col] = p;
            rmsDest[col] = Math.Min(r, p);
        }
    }
}
