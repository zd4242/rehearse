using System.IO;
using System.Threading;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using YoutubeExplode.Videos;

namespace Rehearse.Services.TablatureExtraction;

public sealed class TablatureVideoSourceResolver(
    IVideoStorageService videoStorageService,
    IYouTubeVideoDownloaderService youTubeDownloader,
    ILoggingService loggingService) : ITablatureVideoSourceResolver
{
    private const int _maxTemporaryDownloadHeight = 1080;
    private const string _temporaryDirectoryName = "RehearseTabExtract";

    public async Task<ResolvedVideoSource> ResolveAsync(
        Song song,
        VideoMediaBase media,
        IProgress<double>? downloadProgress = null,
        CancellationToken cancellationToken = default)
    {
        switch (media)
        {
            case LocalVideoMedia local:
                return ResolveLocal(local)
                       ?? throw new FileNotFoundException("The video file is missing from disk.");

            case YouTubeVideoMedia youTube:
                var existingCopy = FindLocalCopyCandidates(song, youTube)
                    .Select(ResolveLocal)
                    .FirstOrDefault(source => source != null);

                return existingCopy
                       ?? await DownloadTemporaryAsync(youTube, downloadProgress, cancellationToken).ConfigureAwait(false);

            default:
                throw new NotSupportedException($"Cannot extract tablature from {media.GetType().Name}.");
        }
    }

    /// <summary>
    /// Local videos of the same YouTube video within the song, with the one explicitly linked to
    /// the YouTube tab first.
    /// </summary>
    public static IEnumerable<LocalVideoMedia> FindLocalCopyCandidates(Song song, YouTubeVideoMedia youTube)
    {
        var localVideos = song.Media.OfType<LocalVideoMedia>().ToList();

        var linked = localVideos.Where(l => youTube.LinkedMediaId == l.Id);
        var sameVideo = localVideos.Where(l => IsSameYouTubeVideo(l.SourceYouTubeUrl, youTube.YouTubeUrl));

        return linked.Concat(sameVideo).Distinct();
    }

    private static bool IsSameYouTubeVideo(string? firstUrl, string? secondUrl)
    {
        if (string.IsNullOrWhiteSpace(firstUrl) || string.IsNullOrWhiteSpace(secondUrl))
            return false;

        var first = VideoId.TryParse(firstUrl);
        var second = VideoId.TryParse(secondUrl);
        return first != null && first == second;
    }

    private ResolvedVideoSource? ResolveLocal(LocalVideoMedia local)
    {
        var path = videoStorageService.GetVideoPath(local.VideoId);
        return File.Exists(path) ? new ResolvedVideoSource(path, isTemporary: false) : null;
    }

    private async Task<ResolvedVideoSource> DownloadTemporaryAsync(
        YouTubeVideoMedia youTube,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(youTube.YouTubeUrl))
            throw new InvalidOperationException("This YouTube tab has no video link.");

        var manifest = await youTubeDownloader.GetStreamManifestAsync(youTube.YouTubeUrl).ConfigureAwait(false)
                       ?? throw new InvalidOperationException("Could not read the YouTube video's available streams.");

        var streams = VideoStreamOption.DeduplicateMp4Streams(manifest.GetVideoOnlyStreams());
        var options = VideoStreamOption.BuildOptions(streams, showAv1Options: false);
        var chosen = VideoStreamOption.SelectOptionAtOrBelowHeight(options, _maxTemporaryDownloadHeight)
                     ?? throw new InvalidOperationException("The YouTube video has no downloadable video stream.");

        var directory = Path.Combine(Path.GetTempPath(), _temporaryDirectoryName);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{Guid.NewGuid()}.{chosen.Stream.Container}");

        await youTubeDownloader.DownloadVideoStreamAsync(chosen.Stream, path, progress, cancellationToken)
            .ConfigureAwait(false);

        return new ResolvedVideoSource(path, isTemporary: true, () => DeleteTemporaryFile(path));
    }

    private void DeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            loggingService.Warning($"Failed to delete temporary tablature extraction video {path}: {ex.Message}");
        }
    }
}
