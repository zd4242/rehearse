using Rehearse.Sync;

namespace Rehearse.Tests.Sync;

public class SyncDiffCalculatorTests
{
    [Fact]
    public void ComputesMissingImagesOrphansAndCatalogChange()
    {
        var keptId = Guid.NewGuid();
        var missingId = Guid.NewGuid();
        var orphanId = Guid.NewGuid();

        var manifest = new SyncManifest(
            SchemaVersion: 1,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            SongsSha256: "abc123",
            SongCount: 2,
            Images:
            [
                new SyncAssetEntry(keptId, 100),
                new SyncAssetEntry(missingId, 200),
                new SyncAssetEntry(missingId, 200) // duplicate should be ignored
            ],
            Videos: []);

        var diff = SyncDiffCalculator.Compute(manifest, "oldhash", new HashSet<Guid> { keptId, orphanId });

        Assert.True(diff.NeedsSongsUpdate);
        Assert.Single(diff.ImagesToDownload);
        Assert.Equal(missingId, diff.ImagesToDownload[0].Id);
        Assert.Single(diff.OrphanImagesToDelete);
        Assert.Equal(orphanId, diff.OrphanImagesToDelete[0]);
    }

    [Fact]
    public void SkipsCatalogUpdateWhenShaMatchesCaseInsensitively()
    {
        var imageId = Guid.NewGuid();
        var manifest = new SyncManifest(
            SchemaVersion: 1,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            SongsSha256: "DEADBEEF",
            SongCount: 1,
            Images: [new SyncAssetEntry(imageId, 50)],
            Videos: []);

        var diff = SyncDiffCalculator.Compute(manifest, "deadbeef", new HashSet<Guid> { imageId });

        Assert.False(diff.NeedsSongsUpdate);
        Assert.Empty(diff.ImagesToDownload);
        Assert.Empty(diff.OrphanImagesToDelete);
    }
}
