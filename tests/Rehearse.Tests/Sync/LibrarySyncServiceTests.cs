using System.Text.Json;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;
using Rehearse.Sync;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests.Sync;

public class LibrarySyncServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly AppDataPaths _paths;

    public LibrarySyncServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"rehearse-sync-test-{Guid.NewGuid():N}");
        _paths = new AppDataPaths(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task SyncsNewImagesUpdatesCatalogAndPrunesOrphans()
    {
        Directory.CreateDirectory(_paths.ImagesDirectory);
        var orphanId = Guid.NewGuid();
        var keepId = Guid.NewGuid();
        var newId = Guid.NewGuid();

        await File.WriteAllBytesAsync(Path.Combine(_paths.ImagesDirectory, $"{orphanId:D}.png"), [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(_paths.ImagesDirectory, $"{keepId:D}.png"), [4, 5, 6]);

        var song = new Song
        {
            Title = "Test Song",
            Media = [new TablatureMedia { ImageIds = [keepId, newId] }]
        };
        var songsBytes = JsonSerializer.SerializeToUtf8Bytes(new SongData { Songs = [song] }, SongDataReader.JsonOptions);
        var fakeSource = new FakeSyncSource(
            songsBytes,
            new Dictionary<Guid, byte[]>
            {
                [keepId] = [4, 5, 6],
                [newId] = [7, 8, 9, 10]
            });

        var service = new LibrarySyncService(_paths, new FakeLoggingService());
        var result = await service.SyncAsync(fakeSource);

        Assert.True(result.SongsUpdated);
        Assert.Equal(1, result.SongCount);
        Assert.Equal(1, result.ImagesDownloaded);
        Assert.Equal(1, result.ImagesDeleted);
        Assert.True(File.Exists(_paths.SongsFilePath));
        Assert.True(File.Exists(Path.Combine(_paths.ImagesDirectory, $"{newId:D}.png")));
        Assert.Equal(new byte[] { 7, 8, 9, 10 }, await File.ReadAllBytesAsync(Path.Combine(_paths.ImagesDirectory, $"{newId:D}.png")));
        Assert.False(File.Exists(Path.Combine(_paths.ImagesDirectory, $"{orphanId:D}.png")));
        Assert.Equal([newId], fakeSource.RequestedImages);

        // Second sync with nothing changed should be a no-op.
        var secondResult = await service.SyncAsync(fakeSource);
        Assert.False(secondResult.SongsUpdated);
        Assert.Equal(0, secondResult.ImagesDownloaded);
        Assert.Equal(0, secondResult.ImagesDeleted);
    }

    [Fact]
    public async Task DoesNotOverwriteExistingSongsWhenImageDownloadFails()
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        var existingSong = new Song { Title = "Original" };
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(new SongData { Songs = [existingSong] }, SongDataReader.JsonOptions);
        await File.WriteAllBytesAsync(_paths.SongsFilePath, originalBytes);

        var failingImageId = Guid.NewGuid();
        var updatedSong = new Song
        {
            Title = "Updated",
            Media = [new TablatureMedia { ImageIds = [failingImageId] }]
        };
        var updatedBytes = JsonSerializer.SerializeToUtf8Bytes(new SongData { Songs = [updatedSong] }, SongDataReader.JsonOptions);
        var fakeSource = new FakeSyncSource(updatedBytes, new Dictionary<Guid, byte[]> { [failingImageId] = [1] })
        {
            FailOnImageId = failingImageId
        };

        var service = new LibrarySyncService(_paths, new FakeLoggingService());
        await Assert.ThrowsAsync<IOException>(() => service.SyncAsync(fakeSource));

        // Original catalog must remain intact.
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(_paths.SongsFilePath));
    }

    private sealed class FakeSyncSource : ISyncSource
    {
        private readonly byte[] _songsBytes;
        private readonly Dictionary<Guid, byte[]> _images;

        public List<Guid> RequestedImages { get; } = [];
        public Guid? FailOnImageId { get; set; }

        public FakeSyncSource(byte[] songsBytes, Dictionary<Guid, byte[]> images)
        {
            _songsBytes = songsBytes;
            _images = images;
        }

        public Task<SyncManifest> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            var manifest = new SyncManifest(
                SchemaVersion: 1,
                GeneratedAtUtc: DateTimeOffset.UtcNow,
                SongsSha256: SyncFileHashing.ComputeSha256Hex(_songsBytes),
                SongCount: 1,
                Images: _images.Select(kvp => new SyncAssetEntry(kvp.Key, kvp.Value.Length)).ToList(),
                Videos: []);

            return Task.FromResult(manifest);
        }

        public Task<byte[]> DownloadSongsJsonAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_songsBytes);

        public async Task DownloadImageAsync(Guid imageId, Stream destination, CancellationToken cancellationToken = default)
        {
            RequestedImages.Add(imageId);
            if (FailOnImageId == imageId)
                throw new IOException("Simulated network drop.");

            await destination.WriteAsync(_images[imageId], cancellationToken);
        }
    }
}
