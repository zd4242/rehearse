using System.IO;
using System.Threading;
using Rehearse.Services;
using Rehearse.Services.Contracts;

namespace Rehearse.Sync;

/// <summary>
/// Performs an incremental, one-way mirror from an <see cref="ISyncSource"/> into a local
/// <see cref="AppDataPaths"/> directory. Images are written before replacing songs.json so the
/// library never points at missing pages if a sync is interrupted.
/// </summary>
public sealed class LibrarySyncService
{
    private readonly AppDataPaths _paths;
    private readonly ILoggingService _loggingService;

    public LibrarySyncService(AppDataPaths paths, ILoggingService loggingService)
    {
        _paths = paths;
        _loggingService = loggingService;
    }

    public async Task<SyncResult> SyncAsync(
        ISyncSource source,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        Directory.CreateDirectory(_paths.ImagesDirectory);

        progress?.Report(new SyncProgress("Checking desktop library...", 0, 1));

        var manifest = await source.GetManifestAsync(cancellationToken).ConfigureAwait(false);
        var localSongsSha = File.Exists(_paths.SongsFilePath)
            ? await SyncFileHashing.ComputeFileSha256HexAsync(_paths.SongsFilePath, cancellationToken).ConfigureAwait(false)
            : null;
        var localImageIds = EnumerateLocalImageIds();

        var diff = SyncDiffCalculator.Compute(manifest, localSongsSha, localImageIds);

        var totalSteps = diff.ImagesToDownload.Count + (diff.NeedsSongsUpdate ? 1 : 0);
        var completedSteps = 0;

        if (totalSteps == 0 && diff.OrphanImagesToDelete.Count == 0)
        {
            progress?.Report(new SyncProgress("Already up to date.", 1, 1));
            return new SyncResult(
                SongsUpdated: false,
                SongCount: manifest.SongCount,
                ImagesDownloaded: 0,
                ImagesDeleted: 0,
                CompletedAtUtc: DateTimeOffset.UtcNow);
        }

        var downloadedCount = 0;
        for (var i = 0; i < diff.ImagesToDownload.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = diff.ImagesToDownload[i];
            progress?.Report(new SyncProgress(
                $"Downloading page {i + 1} of {diff.ImagesToDownload.Count}...",
                completedSteps,
                Math.Max(1, totalSteps)));

            var targetPath = Path.Combine(_paths.ImagesDirectory, $"{entry.Id}.png");
            await AtomicFile.WriteAsync(
                targetPath,
                stream => source.DownloadImageAsync(entry.Id, stream, cancellationToken)).ConfigureAwait(false);

            downloadedCount++;
            completedSteps++;
        }

        if (diff.NeedsSongsUpdate)
        {
            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new SyncProgress(
                "Updating song catalog...",
                completedSteps,
                Math.Max(1, totalSteps)));

            var songsBytes = await source.DownloadSongsJsonAsync(cancellationToken).ConfigureAwait(false);

            // Validate before committing so a corrupt payload cannot overwrite the local catalog.
            await using (var validationStream = new MemoryStream(songsBytes, writable: false))
            {
                await SongDataReader.ReadAsync(validationStream).ConfigureAwait(false);
            }

            await AtomicFile.WriteAsync(
                _paths.SongsFilePath,
                stream => stream.WriteAsync(songsBytes, cancellationToken).AsTask()).ConfigureAwait(false);

            completedSteps++;
        }

        var deletedCount = DeleteOrphanImages(diff.OrphanImagesToDelete);

        progress?.Report(new SyncProgress(
            "Sync complete.",
            Math.Max(1, totalSteps),
            Math.Max(1, totalSteps)));

        return new SyncResult(
            SongsUpdated: diff.NeedsSongsUpdate,
            SongCount: manifest.SongCount,
            ImagesDownloaded: downloadedCount,
            ImagesDeleted: deletedCount,
            CompletedAtUtc: DateTimeOffset.UtcNow);
    }

    private HashSet<Guid> EnumerateLocalImageIds()
    {
        var ids = new HashSet<Guid>();
        if (!Directory.Exists(_paths.ImagesDirectory))
            return ids;

        foreach (var filePath in Directory.EnumerateFiles(_paths.ImagesDirectory, "*.png"))
        {
            var stem = Path.GetFileNameWithoutExtension(filePath);
            if (Guid.TryParseExact(stem, "D", out var id) && id != Guid.Empty)
                ids.Add(id);
        }

        return ids;
    }

    private int DeleteOrphanImages(IReadOnlyList<Guid> orphanIds)
    {
        var deleted = 0;
        foreach (var id in orphanIds)
        {
            var path = Path.Combine(_paths.ImagesDirectory, $"{id}.png");
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    deleted++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _loggingService.Warning($"Failed to delete orphaned tablature image {id}: {ex.Message}");
            }
        }

        return deleted;
    }
}
