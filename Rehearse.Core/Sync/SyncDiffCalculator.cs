namespace Rehearse.Sync;

public sealed record SyncDiff(
    bool NeedsSongsUpdate,
    IReadOnlyList<SyncAssetEntry> ImagesToDownload,
    IReadOnlyList<Guid> OrphanImagesToDelete);

public static class SyncDiffCalculator
{
    public static SyncDiff Compute(
        SyncManifest manifest,
        string? localSongsSha256,
        IReadOnlySet<Guid> localImageIds)
    {
        var needsSongsUpdate = string.IsNullOrWhiteSpace(localSongsSha256)
            || !string.Equals(manifest.SongsSha256, localSongsSha256, StringComparison.OrdinalIgnoreCase);

        var desiredImageIds = new HashSet<Guid>();
        var imagesToDownload = new List<SyncAssetEntry>();

        foreach (var image in manifest.Images)
        {
            if (image.Id == Guid.Empty || !desiredImageIds.Add(image.Id))
                continue;

            if (!localImageIds.Contains(image.Id))
                imagesToDownload.Add(image);
        }

        var orphans = localImageIds
            .Where(id => id != Guid.Empty && !desiredImageIds.Contains(id))
            .ToList();

        return new SyncDiff(needsSongsUpdate, imagesToDownload, orphans);
    }
}
