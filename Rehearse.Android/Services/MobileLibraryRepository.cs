using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Avalonia.Media.Imaging;
using Rehearse.Models;
using Rehearse.Services;
using Rehearse.Services.Contracts;

namespace Rehearse.Mobile.Services;

public sealed class MobileLibraryRepository
{
    private readonly AppDataPaths _paths;
    private readonly IImageStorageService _imageStorage;
    private readonly ILoggingService _loggingService;
    private readonly BehaviorSubject<IReadOnlyList<Song>> _songsSubject = new([]);

    public IObservable<IReadOnlyList<Song>> SongsUpdated => _songsSubject.AsObservable();
    public IReadOnlyList<Song> CurrentSongs => _songsSubject.Value;

    public MobileLibraryRepository(
        AppDataPaths paths,
        IImageStorageService imageStorage,
        ILoggingService loggingService)
    {
        _paths = paths;
        _imageStorage = imageStorage;
        _loggingService = loggingService;
    }

    public async Task<IReadOnlyList<Song>> ReloadAsync()
    {
        if (!File.Exists(_paths.SongsFilePath))
        {
            _songsSubject.OnNext([]);
            return [];
        }

        try
        {
            await using var stream = new FileStream(
                _paths.SongsFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 65536,
                useAsync: true);

            var result = await SongDataReader.ReadAsync(stream).ConfigureAwait(false);
            _songsSubject.OnNext(result.Songs);
            return result.Songs;
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to load synced songs on mobile.", ex);
            return _songsSubject.Value;
        }
    }

    public Bitmap? LoadTablatureImage(Guid imageId) => _imageStorage.LoadImage(imageId);

    public (int ImageCount, long TotalBytes) GetLocalCacheStats()
    {
        if (!Directory.Exists(_paths.ImagesDirectory))
            return (0, 0);

        var count = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(_paths.ImagesDirectory, "*.png"))
        {
            count++;
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }
        }

        return (count, bytes);
    }
}
