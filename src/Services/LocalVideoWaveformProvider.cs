using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

/// <summary>
/// Extracts and disk-caches normalized Peak + RMS audio waveforms for local videos via FFmpeg so
/// the timeline can render high-resolution beat/transient shapes without touching LibVLC.
/// </summary>
public sealed class LocalVideoWaveformProvider : IVideoWaveformService
{
    private const int _sampleRateHz = 4000;
    private const int _cacheFormatVersion = 2;

    private readonly ILoggingService _loggingService;
    private readonly string _cacheDirectory;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _videoLocks = new();
    private readonly IFfmpegPathService _ffmpegPaths;
    private bool _ffmpegUnavailableLogged;

    private sealed record WaveformCacheMetadata(
        int FormatVersion,
        long SourceFileLength,
        long SourceLastWriteUtcTicks,
        double DurationSeconds,
        int BucketCount);

    public LocalVideoWaveformProvider(ILoggingService loggingService, IFfmpegPathService? ffmpegPaths = null)
        : this(loggingService, AppDataPaths.Default.WaveformsCacheDirectory, ffmpegPaths)
    {
    }

    public LocalVideoWaveformProvider(ILoggingService loggingService, string cacheDirectory, IFfmpegPathService? ffmpegPaths = null)
    {
        _loggingService = loggingService;
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<AudioWaveform?> GetLocalWaveformAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        if (duration.TotalSeconds < 0.5 || !File.Exists(videoPath))
            return null;

        var gate = _videoLocks.GetOrAdd(videoId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sourceInfo = new FileInfo(videoPath);
            var dataPath = GetDataPath(videoId);
            var metaPath = GetMetadataPath(videoId);

            var cached = TryLoadFromCache(dataPath, metaPath, sourceInfo, duration);
            if (cached != null)
                return cached;

            return await ExtractAndCacheAsync(videoId, videoPath, duration, sourceInfo, dataPath, metaPath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to prepare local waveform for {videoId}: {ex.Message}");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public void DeleteCachedWaveform(Guid videoId)
    {
        TryDeleteFile(GetDataPath(videoId));
        TryDeleteFile(GetMetadataPath(videoId));
    }

    public void ClearAllCache()
    {
        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            TryDeleteFile(file);
    }

    private string GetDataPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.wf");
    private string GetMetadataPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.json");

    private static AudioWaveform? TryLoadFromCache(
        string dataPath,
        string metaPath,
        FileInfo sourceInfo,
        TimeSpan duration)
    {
        if (!File.Exists(dataPath) || !File.Exists(metaPath))
            return null;

        try
        {
            var json = File.ReadAllText(metaPath);
            var meta = JsonSerializer.Deserialize<WaveformCacheMetadata>(json);
            if (meta == null
                || meta.FormatVersion != _cacheFormatVersion
                || meta.SourceFileLength != sourceInfo.Length
                || meta.SourceLastWriteUtcTicks != sourceInfo.LastWriteTimeUtc.Ticks
                || meta.BucketCount <= 0
                || meta.DurationSeconds <= 0)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(dataPath);
            if (bytes.Length != meta.BucketCount * 2)
                return null;

            var peaks = new byte[meta.BucketCount];
            var rms = new byte[meta.BucketCount];
            Buffer.BlockCopy(bytes, 0, peaks, 0, meta.BucketCount);
            Buffer.BlockCopy(bytes, meta.BucketCount, rms, 0, meta.BucketCount);
            return new AudioWaveform(peaks, rms, duration > TimeSpan.Zero ? duration : TimeSpan.FromSeconds(meta.DurationSeconds));
        }
        catch
        {
            return null;
        }
    }

    private async Task<AudioWaveform?> ExtractAndCacheAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        FileInfo sourceInfo,
        string dataPath,
        string metaPath,
        CancellationToken cancellationToken)
    {
        var extracted = await RunFfmpegExtractAsync(videoPath, duration, cancellationToken).ConfigureAwait(false);
        if (extracted == null)
            return null;

        var (peaks, rms) = AudioWaveform.NormalizeQuantized(extracted.Value.RawPeaks, extracted.Value.RawRms);
        var tempDataPath = Path.Combine(_cacheDirectory, $"{videoId}.{Guid.NewGuid():N}.tmp.wf");
        try
        {
            var bytes = new byte[peaks.Length * 2];
            Buffer.BlockCopy(peaks, 0, bytes, 0, peaks.Length);
            Buffer.BlockCopy(rms, 0, bytes, peaks.Length, rms.Length);
            await File.WriteAllBytesAsync(tempDataPath, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(tempDataPath, dataPath, overwrite: true);

            var meta = new WaveformCacheMetadata(
                _cacheFormatVersion,
                sourceInfo.Length,
                sourceInfo.LastWriteTimeUtc.Ticks,
                duration.TotalSeconds,
                peaks.Length);

            await AtomicFile.WriteAsync(metaPath, async stream =>
            {
                await JsonSerializer.SerializeAsync(stream, meta, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);

            return new AudioWaveform(peaks, rms, duration);
        }
        finally
        {
            TryDeleteFile(tempDataPath);
        }
    }

    private async Task<(float[] RawPeaks, float[] RawRms)?> RunFfmpegExtractAsync(
        string videoPath,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPaths.FfmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-nostdin");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add(_sampleRateHz.ToString());
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("s16le");
        psi.ArgumentList.Add("pipe:1");

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc == null)
                return null;

            try
            {
                proc.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch
            {
                // Process may exit before priority is set.
            }

            using var reg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch
                {
                }
            });

            var errTask = proc.StandardError.ReadToEndAsync(cancellationToken);

            var expectedSamples = Math.Max(1L, (long)Math.Round(duration.TotalSeconds * _sampleRateHz));
            var bucketCount = AudioWaveform.ComputeBucketCount(duration);
            var peaks = new float[bucketCount];
            var sumSquares = new double[bucketCount];
            var counts = new int[bucketCount];
            var buffer = ArrayPool<byte>.Shared.Rent(16384);
            long sampleIndex = 0;
            bool hasLeftover = false;
            byte leftover = 0;

            try
            {
                var stdout = proc.StandardOutput.BaseStream;
                while (true)
                {
                    var read = await stdout.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                        .ConfigureAwait(false);
                    if (read <= 0)
                        break;

                    int offset = 0;
                    if (hasLeftover)
                    {
                        var sample = (short)(leftover | (buffer[0] << 8));
                        AccumulateSample(peaks, sumSquares, counts, sampleIndex++, expectedSamples, sample);
                        hasLeftover = false;
                        offset = 1;
                    }

                    int remaining = read - offset;
                    int sampleCount = remaining / 2;
                    sampleIndex = AccumulateChunk(peaks, sumSquares, counts, sampleIndex, expectedSamples, buffer, offset, sampleCount);

                    if ((remaining & 1) == 1)
                    {
                        leftover = buffer[read - 1];
                        hasLeftover = true;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var errText = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0 || sampleIndex == 0)
            {
                if (!string.IsNullOrWhiteSpace(errText))
                    _loggingService.Warning($"FFmpeg waveform extraction exited with {proc.ExitCode}: {errText.Trim()}");

                return null;
            }

            var rms = new float[bucketCount];
            for (int i = 0; i < bucketCount; i++)
            {
                if (counts[i] > 0)
                    rms[i] = (float)Math.Sqrt(sumSquares[i] / counts[i]);
            }

            return (peaks, rms);
        }
        catch (Win32Exception ex)
        {
            if (!_ffmpegUnavailableLogged)
            {
                _ffmpegUnavailableLogged = true;
                _loggingService.Warning($"FFmpeg not available for waveform generation: {ex.Message}");
            }

            return null;
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static long AccumulateChunk(
        float[] peaks,
        double[] sumSquares,
        int[] counts,
        long sampleIndex,
        long expectedSamples,
        byte[] buffer,
        int offset,
        int sampleCount)
    {
        var shorts = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(offset, sampleCount * 2));
        for (int i = 0; i < shorts.Length; i++)
            AccumulateSample(peaks, sumSquares, counts, sampleIndex++, expectedSamples, shorts[i]);

        return sampleIndex;
    }

    private static void AccumulateSample(
        float[] peaks,
        double[] sumSquares,
        int[] counts,
        long sampleIndex,
        long expectedSamples,
        short sample)
    {
        var bucket = (int)(sampleIndex * peaks.Length / expectedSamples);
        if (bucket >= peaks.Length)
            bucket = peaks.Length - 1;
        else if (bucket < 0)
            bucket = 0;

        var abs = Math.Abs((int)sample) / 32768f;
        if (abs > peaks[bucket])
            peaks[bucket] = abs;

        sumSquares[bucket] += abs * (double)abs;
        counts[bucket]++;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
