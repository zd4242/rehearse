namespace Rehearse.Models;

/// <summary>
/// Normalized audio amplitude peaks for one video, sampled into fixed time buckets so the
/// timeline can render an audio waveform backdrop at any zoom level without allocations.
/// </summary>
public sealed class AudioWaveform
{
    public const int DefaultBucketCount = 2400;

    private readonly float[] _peaks;

    public TimeSpan Duration { get; }
    public int BucketCount => _peaks.Length;
    public ReadOnlySpan<float> Peaks => _peaks;

    public AudioWaveform(float[] peaks, TimeSpan duration)
    {
        _peaks = peaks ?? throw new ArgumentNullException(nameof(peaks));
        Duration = duration;
    }

    /// <summary>
    /// Normalizes raw per-bucket amplitude peaks (0..1 or arbitrary positive scale) using the
    /// 98th percentile peak so a single loud transient does not flatten the rest of the track.
    /// </summary>
    public static float[] NormalizePeaks(float[] rawPeaks)
    {
        if (rawPeaks.Length == 0)
            return [];

        var nonZero = new List<float>(rawPeaks.Length);
        for (int i = 0; i < rawPeaks.Length; i++)
        {
            if (rawPeaks[i] > 0f)
                nonZero.Add(rawPeaks[i]);
        }

        if (nonZero.Count == 0)
            return new float[rawPeaks.Length];

        nonZero.Sort();
        var refIndex = Math.Clamp((int)Math.Floor((nonZero.Count - 1) * 0.98), 0, nonZero.Count - 1);
        var referencePeak = nonZero[refIndex];
        if (referencePeak <= 1e-6f)
            referencePeak = nonZero[^1];

        var normalized = new float[rawPeaks.Length];
        for (int i = 0; i < rawPeaks.Length; i++)
        {
            var value = rawPeaks[i] / referencePeak;
            normalized[i] = Math.Clamp(value, 0f, 1f);
        }

        return normalized;
    }

    /// <summary>
    /// Builds a normalized waveform directly from signed 16-bit mono PCM samples.
    /// </summary>
    public static AudioWaveform FromPcm16(ReadOnlySpan<short> samples, TimeSpan duration, int bucketCount = DefaultBucketCount)
    {
        if (samples.IsEmpty || duration <= TimeSpan.Zero || bucketCount <= 0)
            return new AudioWaveform([], duration);

        var count = Math.Min(bucketCount, samples.Length);
        var raw = new float[count];
        for (int i = 0; i < samples.Length; i++)
        {
            var bucket = (int)((long)i * count / samples.Length);
            if (bucket >= count)
                bucket = count - 1;

            var abs = Math.Abs((int)samples[i]) / 32768f;
            if (abs > raw[bucket])
                raw[bucket] = abs;
        }

        return new AudioWaveform(NormalizePeaks(raw), duration);
    }

    /// <summary>
    /// Resamples the visible time window [<paramref name="startSeconds"/>, <paramref name="endSeconds"/>]
    /// into <paramref name="destination"/> columns, taking the max peak covered by each column.
    /// </summary>
    public void SampleRange(double startSeconds, double endSeconds, Span<float> destination)
    {
        if (destination.IsEmpty)
            return;

        destination.Clear();
        var totalSec = Duration.TotalSeconds;
        if (_peaks.Length == 0 || totalSec <= 0 || endSeconds <= startSeconds)
            return;

        var cols = destination.Length;
        var spanSec = endSeconds - startSeconds;
        var bucketsPerSec = _peaks.Length / totalSec;

        for (int col = 0; col < cols; col++)
        {
            var t0 = startSeconds + (col / (double)cols) * spanSec;
            var t1 = startSeconds + ((col + 1) / (double)cols) * spanSec;

            if (t1 <= 0 || t0 >= totalSec)
                continue;

            var b0 = Math.Clamp((int)Math.Floor(t0 * bucketsPerSec), 0, _peaks.Length - 1);
            var b1 = Math.Clamp((int)Math.Ceiling(t1 * bucketsPerSec) - 1, b0, _peaks.Length - 1);

            float maxPeak = 0f;
            for (int b = b0; b <= b1; b++)
            {
                if (_peaks[b] > maxPeak)
                    maxPeak = _peaks[b];
            }

            destination[col] = maxPeak;
        }
    }
}
