using Avalonia.Media.Imaging;
using Rehearse.Services.Contracts;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace Rehearse.Services;

/// <summary>
/// Extracts and disk-caches a single preview frame for local videos via FFmpeg so paused videos
/// can display their frame before LibVLC begins playback.
/// </summary>
public sealed class LocalVideoThumbnailProvider : IVideoThumbnailService
{
    private const int _maxWidth = 1280;

    private readonly ILoggingService _loggingService;
    private readonly string _cacheDirectory;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _videoLocks = new();
    private readonly IFfmpegPathService _ffmpegPaths;
    private bool _ffmpegUnavailableLogged;

    private sealed record ThumbnailCacheMetadata(
        long SourceFileLength,
        long SourceLastWriteUtcTicks,
        long PositionMilliseconds);

    public LocalVideoThumbnailProvider(ILoggingService loggingService, IFfmpegPathService? ffmpegPaths = null)
        : this(loggingService, AppDataPaths.Default.ThumbnailsCacheDirectory, ffmpegPaths)
    {
    }

    public LocalVideoThumbnailProvider(ILoggingService loggingService, string cacheDirectory, IFfmpegPathService? ffmpegPaths = null)
    {
        _loggingService = loggingService;
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<Bitmap?> GetLocalThumbnailAsync(
        Guid videoId,
        string videoPath,
        TimeSpan position,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(videoPath))
            return null;

        var normalizedPosition = NormalizePosition(position);
        var positionMs = (long)Math.Round(normalizedPosition.TotalMilliseconds);

        var gate = _videoLocks.GetOrAdd(videoId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sourceInfo = new FileInfo(videoPath);
            var jpgPath = GetThumbnailPath(videoId);
            var metaPath = GetMetadataPath(videoId);

            var cached = TryLoadFromCache(jpgPath, metaPath, sourceInfo, positionMs);
            if (cached != null)
                return cached;

            return await ExtractAndCacheAsync(
                    videoId,
                    videoPath,
                    normalizedPosition,
                    positionMs,
                    sourceInfo,
                    jpgPath,
                    metaPath,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to prepare local thumbnail for {videoId}: {ex.Message}");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public void DeleteCachedThumbnail(Guid videoId)
    {
        TryDeleteFile(GetThumbnailPath(videoId));
        TryDeleteFile(GetMetadataPath(videoId));
    }

    public void ClearAllCache()
    {
        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            TryDeleteFile(file);
    }

    public static TimeSpan NormalizePosition(TimeSpan position)
    {
        if (position <= TimeSpan.Zero)
            return TimeSpan.Zero;

        // Quantize to 100ms so minor floating-point drift in saved positions still hits cache.
        var quantizedMs = (long)Math.Round(position.TotalMilliseconds / 100.0) * 100L;
        return TimeSpan.FromMilliseconds(quantizedMs);
    }

    private string GetThumbnailPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.jpg");
    private string GetMetadataPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.json");

    private static Bitmap? TryLoadFromCache(
        string jpgPath,
        string metaPath,
        FileInfo sourceInfo,
        long expectedPositionMs)
    {
        if (!File.Exists(jpgPath) || !File.Exists(metaPath))
            return null;

        try
        {
            var json = File.ReadAllText(metaPath);
            var meta = JsonSerializer.Deserialize<ThumbnailCacheMetadata>(json);
            if (meta == null
                || meta.SourceFileLength != sourceInfo.Length
                || meta.SourceLastWriteUtcTicks != sourceInfo.LastWriteTimeUtc.Ticks
                || meta.PositionMilliseconds != expectedPositionMs)
            {
                return null;
            }

            return LoadBitmapUnlocked(jpgPath);
        }
        catch
        {
            return null;
        }
    }

    private async Task<Bitmap?> ExtractAndCacheAsync(
        Guid videoId,
        string videoPath,
        TimeSpan position,
        long positionMs,
        FileInfo sourceInfo,
        string jpgPath,
        string metaPath,
        CancellationToken cancellationToken)
    {
        var tempJpgPath = Path.Combine(_cacheDirectory, $"{videoId}.{Guid.NewGuid():N}.tmp.jpg");
        try
        {
            var ok = await RunFfmpegFrameAsync(videoPath, tempJpgPath, position, cancellationToken)
                .ConfigureAwait(false);

            // Fast input-seeking near the very end of a stream can occasionally yield no frame;
            // fall back to the first frame so the user still gets a preview.
            if ((!ok || !File.Exists(tempJpgPath)) && position > TimeSpan.Zero)
            {
                TryDeleteFile(tempJpgPath);
                ok = await RunFfmpegFrameAsync(videoPath, tempJpgPath, TimeSpan.Zero, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!ok || !File.Exists(tempJpgPath))
                return null;

            var bitmap = LoadBitmapUnlocked(tempJpgPath);
            if (bitmap == null)
                return null;

            File.Move(tempJpgPath, jpgPath, overwrite: true);

            var meta = new ThumbnailCacheMetadata(
                sourceInfo.Length,
                sourceInfo.LastWriteTimeUtc.Ticks,
                positionMs);

            await AtomicFile.WriteAsync(metaPath, async stream =>
            {
                await JsonSerializer.SerializeAsync(stream, meta, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);

            return bitmap;
        }
        finally
        {
            TryDeleteFile(tempJpgPath);
        }
    }

    private async Task<bool> RunFfmpegFrameAsync(
        string videoPath,
        string outputPath,
        TimeSpan position,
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
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");

        if (position > TimeSpan.Zero)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(position.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        }

        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"scale='min({_maxWidth},iw)':-2:flags=lanczos");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("3");
        psi.ArgumentList.Add(outputPath);

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc == null)
                return false;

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
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var errText = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                _loggingService.Warning($"FFmpeg thumbnail extraction exited with {proc.ExitCode}: {errText.Trim()}");
                return false;
            }

            return true;
        }
        catch (Win32Exception ex)
        {
            if (!_ffmpegUnavailableLogged)
            {
                _ffmpegUnavailableLogged = true;
                _loggingService.Warning($"FFmpeg not available for video thumbnails: {ex.Message}");
            }

            return false;
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static Bitmap? LoadBitmapUnlocked(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length == 0)
            return null;

        using var ms = new MemoryStream(bytes, writable: false);
        return new Bitmap(ms);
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
