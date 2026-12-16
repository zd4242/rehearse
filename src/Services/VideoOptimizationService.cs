using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Services;

public sealed class VideoOptimizationService : IVideoOptimizationService
{
    private readonly IYouTubeVideoDownloaderService _youTubeDownloader;
    private readonly IVideoStorageService _videoStorageService;
    private readonly IVideoProbeService _videoProbeService;
    private readonly ISongDataService _songDataService;
    private readonly ILoggingService _loggingService;
    private readonly IFfmpegPathService _ffmpegPaths;

    public VideoOptimizationService(
        IYouTubeVideoDownloaderService youTubeDownloader,
        IVideoStorageService videoStorageService,
        IVideoProbeService videoProbeService,
        ISongDataService songDataService,
        ILoggingService loggingService,
        IFfmpegPathService? ffmpegPaths = null)
    {
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
        _youTubeDownloader = youTubeDownloader;
        _videoStorageService = videoStorageService;
        _videoProbeService = videoProbeService;
        _songDataService = songDataService;
        _loggingService = loggingService;
    }

    public async Task<VideoOptimizationResult> ReplaceFromYouTubeAsync(
        Song song,
        LocalVideoMedia localVideo,
        string youTubeUrl,
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var oldVideoId = localVideo.VideoId;
        var oldPath = _videoStorageService.GetVideoPath(oldVideoId);
        var oldBytes = File.Exists(oldPath) ? new FileInfo(oldPath).Length : 0;

        var newVideoId = Guid.NewGuid();
        var newPath = _videoStorageService.GetVideoPath(newVideoId);

        try
        {
            await _youTubeDownloader.DownloadAndMuxVideoAsync(
                videoStream, audioStream, newVideoId, progress, cancellationToken).ConfigureAwait(false);

            var newBytes = File.Exists(newPath) ? new FileInfo(newPath).Length : 0;
            var probed = await _videoProbeService.ProbeVideoAsync(newVideoId, newPath, cancellationToken).ConfigureAwait(false);

            ApplyYouTubeMetadata(localVideo, newVideoId, youTubeUrl, videoStream, audioStream, probed);
            await _songDataService.SaveSongAsync(song).ConfigureAwait(false);

            if (oldVideoId != Guid.Empty && oldVideoId != newVideoId)
                TryDeleteOldVideo(oldVideoId);

            return new VideoOptimizationResult(VideoOptimizationOutcome.Succeeded, oldBytes, newBytes);
        }
        catch (OperationCanceledException)
        {
            TryDeleteOldVideo(newVideoId);
            return new VideoOptimizationResult(VideoOptimizationOutcome.Cancelled, oldBytes, oldBytes, "Cancelled.");
        }
        catch (Exception ex)
        {
            TryDeleteOldVideo(newVideoId);
            _loggingService.Error($"Failed to replace video {oldVideoId} from YouTube", ex);
            return new VideoOptimizationResult(VideoOptimizationOutcome.Failed, oldBytes, oldBytes, ex.Message);
        }
    }

    public async Task<VideoOptimizationResult> TranscodeLocallyAsync(
        Song song,
        LocalVideoMedia localVideo,
        int? maxHeight,
        VideoTranscodePreset preset,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var oldVideoId = localVideo.VideoId;
        var sourcePath = _videoStorageService.GetVideoPath(oldVideoId);
        if (!File.Exists(sourcePath))
        {
            return new VideoOptimizationResult(
                VideoOptimizationOutcome.Failed, 0, 0, "The source video file is missing from disk.");
        }

        var oldBytes = new FileInfo(sourcePath).Length;
        var existingMeta = await _videoProbeService.ProbeVideoAsync(oldVideoId, sourcePath, cancellationToken).ConfigureAwait(false);
        var durationSeconds = existingMeta?.DurationSeconds ?? localVideo.DurationSeconds ?? 0;

        var newVideoId = Guid.NewGuid();
        var finalNewPath = _videoStorageService.GetVideoPath(newVideoId);
        var tempOutputPath = Path.Combine(Path.GetDirectoryName(finalNewPath)!, $"{newVideoId}.tmp.mp4");

        try
        {
            var success = await RunFfmpegTranscodeAsync(
                sourcePath, tempOutputPath, maxHeight, preset, durationSeconds, progress, cancellationToken).ConfigureAwait(false);

            if (!success || !File.Exists(tempOutputPath))
            {
                return new VideoOptimizationResult(
                    VideoOptimizationOutcome.Failed, oldBytes, oldBytes, "FFmpeg failed to transcode the video.");
            }

            var newBytes = new FileInfo(tempOutputPath).Length;
            if (newBytes <= 0)
            {
                return new VideoOptimizationResult(
                    VideoOptimizationOutcome.Failed, oldBytes, oldBytes, "Transcoded output file was empty.");
            }

            // Never replace a video with a larger file.
            if (newBytes >= oldBytes)
            {
                return new VideoOptimizationResult(
                    VideoOptimizationOutcome.SkippedNotSmaller,
                    oldBytes,
                    newBytes,
                    $"Skipped: transcoded file ({ByteSizeFormatter.Format(newBytes)}) was not smaller than the original ({ByteSizeFormatter.Format(oldBytes)}).");
            }

            File.Move(tempOutputPath, finalNewPath, overwrite: true);

            var probed = await _videoProbeService.ProbeVideoAsync(newVideoId, finalNewPath, cancellationToken).ConfigureAwait(false);
            ApplyProbedMetadata(localVideo, newVideoId, probed);
            await _songDataService.SaveSongAsync(song).ConfigureAwait(false);

            if (oldVideoId != Guid.Empty && oldVideoId != newVideoId)
                TryDeleteOldVideo(oldVideoId);

            progress?.Report(1.0);
            return new VideoOptimizationResult(VideoOptimizationOutcome.Succeeded, oldBytes, newBytes);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempOutputPath);
            TryDeleteOldVideo(newVideoId);
            return new VideoOptimizationResult(VideoOptimizationOutcome.Cancelled, oldBytes, oldBytes, "Cancelled.");
        }
        catch (Win32Exception ex)
        {
            _loggingService.Error("FFmpeg is not available for local video transcoding", ex);
            return new VideoOptimizationResult(
                VideoOptimizationOutcome.Failed,
                oldBytes,
                oldBytes,
                "FFmpeg was not found. Install FFmpeg, or set its folder in Settings > Updates & Tools, to transcode videos locally.");
        }
        catch (Exception ex)
        {
            TryDeleteOldVideo(newVideoId);
            _loggingService.Error($"Failed to transcode video {oldVideoId}", ex);
            return new VideoOptimizationResult(VideoOptimizationOutcome.Failed, oldBytes, oldBytes, ex.Message);
        }
        finally
        {
            TryDeleteFile(tempOutputPath);
        }
    }

    public async Task<BatchOptimizeSummary> OptimizeBatchAsync(
        IReadOnlyList<BatchOptimizeItem> items,
        int maxHeight,
        VideoTranscodePreset preset,
        Func<Guid, Task>? prepareForSongModificationAsync = null,
        IProgress<BatchOptimizeProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        int optimized = 0;
        int skipped = 0;
        int failed = 0;
        long totalSaved = 0;
        var wasCancelled = false;

        for (int i = 0; i < items.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                wasCancelled = true;
                break;
            }

            var item = items[i];
            if (prepareForSongModificationAsync != null)
                await prepareForSongModificationAsync(item.Song.Id).ConfigureAwait(false);

            var result = await OptimizeSingleBatchItemAsync(
                item, i + 1, items.Count, maxHeight, preset, totalSaved, progress, cancellationToken).ConfigureAwait(false);

            switch (result.Outcome)
            {
                case VideoOptimizationOutcome.Succeeded:
                    optimized++;
                    totalSaved += result.BytesSaved;
                    break;
                case VideoOptimizationOutcome.SkippedNotSmaller:
                    skipped++;
                    break;
                case VideoOptimizationOutcome.Cancelled:
                    wasCancelled = true;
                    break;
                default:
                    failed++;
                    break;
            }

            if (wasCancelled)
                break;
        }

        return new BatchOptimizeSummary(optimized, skipped, failed, wasCancelled, totalSaved);
    }

    private async Task<VideoOptimizationResult> OptimizeSingleBatchItemAsync(
        BatchOptimizeItem item,
        int currentIndex,
        int totalCount,
        int maxHeight,
        VideoTranscodePreset preset,
        long totalSavedSoFar,
        IProgress<BatchOptimizeProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(item.YouTubeUrl))
        {
            progress?.Report(new BatchOptimizeProgress(
                currentIndex, totalCount, item.DisplayTitle, "Checking YouTube streams...", 0, totalSavedSoFar));

            var manifest = await _youTubeDownloader.GetStreamManifestAsync(item.YouTubeUrl).ConfigureAwait(false);
            if (manifest != null)
            {
                var deduped = VideoStreamOption.DeduplicateMp4Streams(manifest.GetVideoOnlyStreams());
                var videoOptions = VideoStreamOption.BuildOptions(deduped, showAv1Options: false);
                var chosenVideo = VideoStreamOption.SelectOptionAtOrBelowHeight(videoOptions, maxHeight);
                var chosenAudio = AudioStreamOption.BuildOptions(manifest.GetAudioOnlyStreams()).FirstOrDefault();

                if (chosenVideo != null && chosenAudio != null)
                {
                    var estimatedBytes = chosenVideo.Stream.Size.Bytes + chosenAudio.Stream.Size.Bytes;
                    if (item.CurrentBytes <= 0 || estimatedBytes < item.CurrentBytes)
                    {
                        var ytProgress = new Progress<double>(p => progress?.Report(new BatchOptimizeProgress(
                            currentIndex,
                            totalCount,
                            item.DisplayTitle,
                            p >= 0.96 ? "Merging YouTube streams..." : $"Downloading {chosenVideo.Stream.VideoQuality.Label}... {p * 100:F0}%",
                            p * 100,
                            totalSavedSoFar)));

                        return await ReplaceFromYouTubeAsync(
                            item.Song,
                            item.Media,
                            item.YouTubeUrl,
                            chosenVideo.Stream,
                            chosenAudio.Stream,
                            ytProgress,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        var ffmpegProgress = new Progress<double>(p => progress?.Report(new BatchOptimizeProgress(
            currentIndex,
            totalCount,
            item.DisplayTitle,
            $"Transcoding locally ({maxHeight}p)... {p * 100:F0}%",
            p * 100,
            totalSavedSoFar)));

        return await TranscodeLocallyAsync(
            item.Song,
            item.Media,
            maxHeight,
            preset,
            ffmpegProgress,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> RunFfmpegTranscodeAsync(
        string sourcePath,
        string outputPath,
        int? maxHeight,
        VideoTranscodePreset preset,
        double durationSeconds,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPaths.FfmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        psi.ArgumentList.Add("-nostdin");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(sourcePath);

        if (maxHeight is > 0)
        {
            psi.ArgumentList.Add("-vf");
            psi.ArgumentList.Add($"scale=-2:'min({maxHeight.Value},ih)'");
        }

        psi.ArgumentList.Add("-c:v");
        psi.ArgumentList.Add("libx264");
        psi.ArgumentList.Add("-preset");
        psi.ArgumentList.Add("medium");
        psi.ArgumentList.Add("-crf");
        psi.ArgumentList.Add(preset.GetCrf().ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-pix_fmt");
        psi.ArgumentList.Add("yuv420p");
        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("+faststart");
        psi.ArgumentList.Add("-c:a");
        psi.ArgumentList.Add("copy");
        psi.ArgumentList.Add("-progress");
        psi.ArgumentList.Add("pipe:1");
        psi.ArgumentList.Add("-nostats");
        psi.ArgumentList.Add(outputPath);

        using var proc = Process.Start(psi);
        if (proc == null)
            return false;

        try
        {
            proc.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch
        {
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

        var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);

        while (true)
        {
            var line = await proc.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;

            if (durationSeconds > 0
                && line.StartsWith("out_time_us=", StringComparison.Ordinal)
                && long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var outTimeUs))
            {
                var ratio = Math.Clamp((outTimeUs / 1_000_000.0) / durationSeconds, 0, 0.99);
                progress?.Report(ratio);
            }
        }

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var errText = await stderrTask.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (proc.ExitCode != 0)
        {
            _loggingService.Warning($"FFmpeg transcode exited with {proc.ExitCode}: {errText.Trim()}");
            return false;
        }

        return true;
    }

    private static void ApplyYouTubeMetadata(
        LocalVideoMedia localVideo,
        Guid newVideoId,
        string youTubeUrl,
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        VideoTechnicalMetadata? probed)
    {
        localVideo.VideoId = newVideoId;
        localVideo.SourceYouTubeUrl = youTubeUrl;
        localVideo.VideoQualityLabel = probed?.QualityLabel ?? videoStream.VideoQuality.Label;
        localVideo.VideoWidth = probed?.Width > 0 ? probed.Width : videoStream.VideoResolution.Width;
        localVideo.VideoHeight = probed?.Height > 0 ? probed.Height : videoStream.VideoResolution.Height;
        localVideo.FrameRate = probed?.FrameRate ?? videoStream.VideoQuality.Framerate;
        localVideo.VideoCodec = probed?.VideoCodec ?? videoStream.VideoCodec;
        localVideo.AudioCodec = probed?.AudioCodec ?? audioStream.AudioCodec;
        localVideo.AudioBitrateKbps = probed?.AudioBitrateKbps ?? (int)Math.Round(audioStream.Bitrate.KiloBitsPerSecond);
        localVideo.DurationSeconds = probed?.DurationSeconds ?? localVideo.DurationSeconds;
    }

    private static void ApplyProbedMetadata(
        LocalVideoMedia localVideo,
        Guid newVideoId,
        VideoTechnicalMetadata? probed)
    {
        localVideo.VideoId = newVideoId;
        if (probed == null)
            return;

        localVideo.VideoQualityLabel = probed.QualityLabel;
        localVideo.VideoWidth = probed.Width;
        localVideo.VideoHeight = probed.Height;
        localVideo.FrameRate = probed.FrameRate;
        localVideo.VideoCodec = probed.VideoCodec;
        localVideo.AudioCodec = probed.AudioCodec;
        localVideo.AudioBitrateKbps = probed.AudioBitrateKbps;
        localVideo.DurationSeconds = probed.DurationSeconds;
    }

    private void TryDeleteOldVideo(Guid videoId)
    {
        try
        {
            _videoStorageService.DeleteVideo(videoId);
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to delete superseded video {videoId}: {ex.Message}");
        }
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
