using System.IO;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests.TablatureExtraction;

public sealed class TablatureVideoSourceResolverTests : IDisposable
{
    private const string _youTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
    private const string _sameVideoShortUrl = "https://youtu.be/dQw4w9WgXcQ";
    private const string _otherUrl = "https://www.youtube.com/watch?v=9bZkp7q19f0";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"RehearseResolverTests-{Guid.NewGuid()}");
    private readonly TempVideoStorage _storage;
    private readonly TablatureVideoSourceResolver _resolver;

    public TablatureVideoSourceResolverTests()
    {
        Directory.CreateDirectory(_directory);
        _storage = new TempVideoStorage(_directory);
        _resolver = new TablatureVideoSourceResolver(
            _storage,
            new FakeYouTubeVideoDownloaderService(),
            new FakeLoggingService());
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task ResolveAsync_LocalVideo_ReturnsItsOwnFileAndLeavesItOnDispose()
    {
        var local = CreateLocalVideo(fileExists: true);

        var source = await _resolver.ResolveAsync(new Song { Title = "Song" }, local);
        await source.DisposeAsync();

        Assert.Equal(_storage.GetVideoPath(local.VideoId), source.Path);
        Assert.False(source.IsTemporary);
        Assert.True(File.Exists(source.Path));
    }

    [Fact]
    public async Task ResolveAsync_LocalVideoMissingFromDisk_Throws()
    {
        var local = CreateLocalVideo(fileExists: false);

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            _resolver.ResolveAsync(new Song { Title = "Song" }, local));
    }

    [Fact]
    public async Task ResolveAsync_YouTubeTabWithLocalCopyOfSameVideo_UsesTheCopyWithoutDownloading()
    {
        var local = CreateLocalVideo(fileExists: true, sourceUrl: _sameVideoShortUrl);
        var youTube = new YouTubeVideoMedia { YouTubeUrl = _youTubeUrl };
        var song = new Song { Title = "Song", Media = [youTube, local] };

        var source = await _resolver.ResolveAsync(song, youTube);

        Assert.Equal(_storage.GetVideoPath(local.VideoId), source.Path);
        Assert.False(source.IsTemporary);
    }

    [Fact]
    public async Task ResolveAsync_YouTubeTabLinkedToLocalVideo_UsesTheLinkedVideo()
    {
        var local = CreateLocalVideo(fileExists: true, sourceUrl: null);
        var youTube = new YouTubeVideoMedia { YouTubeUrl = _youTubeUrl, LinkedMediaId = local.Id };
        var song = new Song { Title = "Song", Media = [youTube, local] };

        var source = await _resolver.ResolveAsync(song, youTube);

        Assert.Equal(_storage.GetVideoPath(local.VideoId), source.Path);
    }

    [Fact]
    public void FindLocalCopyCandidates_IgnoresLocalVideosOfOtherYouTubeVideos()
    {
        var unrelated = CreateLocalVideo(fileExists: true, sourceUrl: _otherUrl);
        var noSource = CreateLocalVideo(fileExists: true, sourceUrl: null);
        var match = CreateLocalVideo(fileExists: true, sourceUrl: _youTubeUrl);
        var youTube = new YouTubeVideoMedia { YouTubeUrl = _youTubeUrl };
        var song = new Song { Title = "Song", Media = [youTube, unrelated, noSource, match] };

        var candidates = TablatureVideoSourceResolver.FindLocalCopyCandidates(song, youTube).ToList();

        Assert.Same(match, Assert.Single(candidates));
    }

    [Fact]
    public async Task ResolveAsync_YouTubeTabWithoutLinkOrCopy_FailsRatherThanGuessing()
    {
        var youTube = new YouTubeVideoMedia { YouTubeUrl = null };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _resolver.ResolveAsync(new Song { Title = "Song", Media = [youTube] }, youTube));
    }

    [Fact]
    public async Task ResolvedVideoSource_Temporary_RunsCleanupOnDispose()
    {
        var cleaned = false;
        var source = new Rehearse.Services.TablatureExtraction.Contracts.ResolvedVideoSource(
            "x.mp4", isTemporary: true, () => cleaned = true);

        await source.DisposeAsync();

        Assert.True(cleaned);
    }

    private LocalVideoMedia CreateLocalVideo(bool fileExists, string? sourceUrl = null)
    {
        var local = new LocalVideoMedia { VideoId = Guid.NewGuid(), SourceYouTubeUrl = sourceUrl };
        if (fileExists)
            File.WriteAllBytes(_storage.GetVideoPath(local.VideoId), [0]);

        return local;
    }

    private sealed class TempVideoStorage(string directory) : IVideoStorageService
    {
        public string GetVideoPath(Guid videoId) => Path.Combine(directory, $"{videoId}.mp4");
        public void DeleteVideo(Guid videoId) => File.Delete(GetVideoPath(videoId));
        public Task ImportVideoAsync(string sourceFilePath, Guid newVideoId) => Task.CompletedTask;
    }
}
