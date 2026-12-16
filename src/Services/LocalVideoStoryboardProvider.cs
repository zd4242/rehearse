using Avalonia.Media.Imaging;
using Rehearse.Models;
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
/// Generates and disk-caches FFmpeg sprite-sheet storyboards for local videos so timeline hover
/// previews scrub instantaneously without touching LibVLC.
/// </summary>
public sealed class LocalVideoStoryboardProvider
{
    private const int _tileTargetWidth = 160;
    private const int _maxFrames = 160;
    private const double _preferredIntervalSec = 2.0;
    private const double _minIntervalSec = 0.5;

    private readonly ILoggingService _loggingService;
    private readonly string _cacheDirectory;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _videoLocks = new();
    private readonly IFfmpegPathService _ffmpegPaths;
    private bool _ffmpegUnavailableLogged;

    private sealed record StoryboardCacheMetadata(
        long SourceFileLength,
        long SourceLastWriteUtcTicks,
        int TileWidth,
        int TileHeight,
        int Columns,
        int Rows,
        double IntervalSeconds,
        int FrameCount);

    public LocalVideoStoryboardProvider(ILoggingService loggingService, IFfmpegPathService? ffmpegPaths = null)
        : this(loggingService, AppDataPaths.Default.StoryboardsCacheDirectory, ffmpegPaths)
    {
    }

    public LocalVideoStoryboardProvider(ILoggingService loggingService, string cacheDirectory, IFfmpegPathService? ffmpegPaths = null)
    {
        _loggingService = loggingService;
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<VideoStoryboard?> GetStoryboardAsync(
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
            var jpgPath = GetSheetPath(videoId);
            var metaPath = GetMetadataPath(videoId);

            var cached = TryLoadFromCache(jpgPath, metaPath, sourceInfo);
            if (cached != null)
                return cached;

            return await GenerateAndCacheAsync(videoId, videoPath, duration, sourceInfo, jpgPath, metaPath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to prepare local storyboard for {videoId}: {ex.Message}");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public void DeleteCachedStoryboard(Guid videoId)
    {
        TryDeleteFile(GetSheetPath(videoId));
        TryDeleteFile(GetMetadataPath(videoId));
    }

    public void ClearAllCache()
    {
        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            TryDeleteFile(file);
    }

    private string GetSheetPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.jpg");
    private string GetMetadataPath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.json");

    private static VideoStoryboard? TryLoadFromCache(string jpgPath, string metaPath, FileInfo sourceInfo)
    {
        if (!File.Exists(jpgPath) || !File.Exists(metaPath))
            return null;

        try
        {
            var json = File.ReadAllText(metaPath);
            var meta = JsonSerializer.Deserialize<StoryboardCacheMetadata>(json);
            if (meta == null
                || meta.SourceFileLength != sourceInfo.Length
                || meta.SourceLastWriteUtcTicks != sourceInfo.LastWriteTimeUtc.Ticks
                || meta.TileWidth <= 0 || meta.TileHeight <= 0
                || meta.Columns <= 0 || meta.Rows <= 0
                || meta.FrameCount <= 0 || meta.IntervalSeconds <= 0)
            {
                return null;
            }

            var bitmap = LoadBitmapUnlocked(jpgPath);
            if (bitmap == null)
                return null;

            return VideoStoryboard.FromSingleSheet(
                bitmap,
                meta.TileWidth,
                meta.TileHeight,
                meta.Columns,
                meta.Rows,
                meta.IntervalSeconds,
                meta.FrameCount);
        }
        catch
        {
            return null;
        }
    }

    private async Task<VideoStoryboard?> GenerateAndCacheAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        FileInfo sourceInfo,
        string jpgPath,
        string metaPath,
        CancellationToken cancellationToken)
    {
        var durationSec = duration.TotalSeconds;
        var targetFrames = Math.Clamp((int)Math.Ceiling(durationSec / _preferredIntervalSec), 1, _maxFrames);
        var intervalSec = Math.Max(_minIntervalSec, durationSec / targetFrames);
        var frameCount = Math.Max(1, (int)Math.Ceiling(durationSec / intervalSec));
        var cols = (int)Math.Ceiling(Math.Sqrt(frameCount));
        var rows = (int)Math.Ceiling((double)frameCount / cols);

        var tempJpgPath = Path.Combine(_cacheDirectory, $"{videoId}.{Guid.NewGuid():N}.tmp.jpg");
        try
        {
            var ok = await RunFfmpegTileAsync(videoPath, tempJpgPath, intervalSec, cols, rows, cancellationToken)
                .ConfigureAwait(false);
            if (!ok || !File.Exists(tempJpgPath))
                return null;

            var bitmap = LoadBitmapUnlocked(tempJpgPath);
            if (bitmap == null)
                return null;

            var tileW = bitmap.PixelSize.Width / cols;
            var tileH = bitmap.PixelSize.Height / rows;
            if (tileW <= 0 || tileH <= 0)
            {
                bitmap.Dispose();
                return null;
            }

            File.Move(tempJpgPath, jpgPath, overwrite: true);

            var meta = new StoryboardCacheMetadata(
                sourceInfo.Length,
                sourceInfo.LastWriteTimeUtc.Ticks,
                tileW,
                tileH,
                cols,
                rows,
                intervalSec,
                frameCount);

            await AtomicFile.WriteAsync(metaPath, async stream =>
            {
                await JsonSerializer.SerializeAsync(stream, meta, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);

            return VideoStoryboard.FromSingleSheet(bitmap, tileW, tileH, cols, rows, intervalSec, frameCount);
        }
        finally
        {
            TryDeleteFile(tempJpgPath);
        }
    }

    private async Task<bool> RunFfmpegTileAsync(
        string videoPath,
        string outputPath,
        double intervalSec,
        int cols,
        int rows,
        CancellationToken cancellationToken)
    {
        var fpsExpr = (1.0 / intervalSec).ToString("0.######", CultureInfo.InvariantCulture);
        var filter = $"fps={fpsExpr},scale={_tileTargetWidth}:-2:flags=fast_bilinear,tile={cols}x{rows}";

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
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add(filter);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("6");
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

            // Drain stderr so ffmpeg never blocks on a full pipe buffer.
            var errTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var errText = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                _loggingService.Warning($"FFmpeg storyboard generation exited with {proc.ExitCode}: {errText.Trim()}");
                return false;
            }

            return true;
        }
        catch (Win32Exception ex)
        {
            if (!_ffmpegUnavailableLogged)
            {
                _ffmpegUnavailableLogged = true;
                _loggingService.Warning($"FFmpeg not available for video preview thumbnails: {ex.Message}");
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
