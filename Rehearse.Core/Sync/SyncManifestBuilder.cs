using System.IO;
using System.Text.Json;
using System.Threading;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;

namespace Rehearse.Sync;

public static class SyncManifestBuilder
{
    public static async Task<SyncManifest> BuildAsync(
        AppDataPaths paths,
        CancellationToken cancellationToken = default)
    {
        var songsBytes = await ReadSongsSnapshotBytesAsync(paths, cancellationToken).ConfigureAwait(false);
        var songsSha256 = SyncFileHashing.ComputeSha256Hex(songsBytes);

        List<Song> songs;
        await using (var stream = new MemoryStream(songsBytes, writable: false))
        {
            var result = await SongDataReader.ReadAsync(stream).ConfigureAwait(false);
            songs = result.Songs;
        }

        var images = new List<SyncAssetEntry>();
        var seenImages = new HashSet<Guid>();
        foreach (var imageId in songs.SelectMany(s => s.Media.OfType<TablatureMedia>()).SelectMany(t => t.ImageIds))
        {
            if (imageId == Guid.Empty || !seenImages.Add(imageId))
                continue;

            var imagePath = Path.Combine(paths.ImagesDirectory, $"{imageId}.png");
            if (!File.Exists(imagePath))
                continue;

            var info = new FileInfo(imagePath);
            images.Add(new SyncAssetEntry(imageId, info.Length));
        }

        var videos = new List<SyncAssetEntry>();
        var seenVideos = new HashSet<Guid>();
        foreach (var videoId in songs.SelectMany(s => s.Media.OfType<LocalVideoMedia>()).Select(v => v.VideoId))
        {
            if (videoId == Guid.Empty || !seenVideos.Add(videoId))
                continue;

            var videoPath = Path.Combine(paths.VideosDirectory, $"{videoId}.mp4");
            if (!File.Exists(videoPath))
                continue;

            var info = new FileInfo(videoPath);
            videos.Add(new SyncAssetEntry(videoId, info.Length));
        }

        return new SyncManifest(
            LanSyncDefaults.ManifestSchemaVersion,
            DateTimeOffset.UtcNow,
            songsSha256,
            songs.Count,
            images,
            videos);
    }

    public static async Task<byte[]> ReadSongsSnapshotBytesAsync(
        AppDataPaths paths,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(paths.SongsFilePath))
            return JsonSerializer.SerializeToUtf8Bytes(new SongData(), SongDataReader.JsonOptions);

        await using var stream = new FileStream(
            paths.SongsFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 65536,
            useAsync: true);

        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory.ToArray();
    }
}
