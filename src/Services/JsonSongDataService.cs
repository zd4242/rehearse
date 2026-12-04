using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

/// <summary>
/// Persists songs to a JSON file. Failures are logged and rethrown for the calling view model to
/// report. The one notification raised here is a warning when a backup fails, since the save itself
/// still succeeded and no caller could otherwise surface it.
/// </summary>
public class JsonSongDataService : ISongDataService
{
    private const string _appDataFolderName = "Rehearse";
    private const string _saveFileName = "songs.json";

    private readonly BehaviorSubject<IReadOnlyList<Song>> _songsUpdatedSubject = new([]);

    private readonly string _filePath;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IBackupService _backupService;
    private readonly IMediaLinkService _mediaLinkService;
    private readonly ISongStateService _songStateService;
    private List<Song> _cachedSongs = [];
    private readonly object _songCacheLock = new();
    private readonly System.Threading.SemaphoreSlim _fileWriteLock = new(1, 1);

    public IObservable<IReadOnlyList<Song>> SongsUpdated => _songsUpdatedSubject.AsObservable();

    public JsonSongDataService(
        INotificationService notificationService,
        ILoggingService loggingService,
        IBackupService backupService,
        IMediaLinkService mediaLinkService,
        ISongStateService songStateService)
    {
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName
        );

        Directory.CreateDirectory(appDataPath);

        _filePath = Path.Combine(appDataPath, _saveFileName);
        _notificationService = notificationService;
        _loggingService = loggingService;
        _backupService = backupService;
        _mediaLinkService = mediaLinkService;
        _songStateService = songStateService;
    }

    public async Task<SongLoadResult> LoadSongsAsync()
    {
        SongLoadResult result;
        bool needsSave;

        try
        {
            (result, needsSave) = await LoadFromDataFileAsync();
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error loading songs from {_filePath}", ex);
            result = await RestoreFromBackupAsync();
            needsSave = true;
        }

        lock (_songCacheLock)
        {
            _cachedSongs = [.. result.Songs];
        }

        _mediaLinkService.WireLinkedPairs(result.Songs);
        _songStateService.PruneOrphans(result.Songs);
        NotifySongsUpdated();

        // The songs are usable either way, so a failed write here is left for the next save to report.
        try
        {
            if (needsSave)
                await WriteAndBackUpAsync();
            else
                await BackUpIfDueAsync();
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to write song data after loading", ex);
        }

        return result;
    }

    private async Task<(SongLoadResult Result, bool NeedsSave)> LoadFromDataFileAsync()
    {
        if (!File.Exists(_filePath))
            return (new SongLoadResult([], MigratedFrom: null, RestoredFromBackup: false), false);

        SongDataReader.Result readResult;
        await using (var stream = File.OpenRead(_filePath))
        {
            readResult = await SongDataReader.ReadAsync(stream);
        }

        if (readResult.WasMigrated)
            PreserveCopyOfDataFile($"v{(int)readResult.SourceVersion}");

        var result = new SongLoadResult(
            readResult.Songs,
            readResult.WasMigrated ? readResult.SourceVersion : null,
            RestoredFromBackup: false);

        return (result, readResult.NeedsSave);
    }

    private async Task<SongLoadResult> RestoreFromBackupAsync()
    {
        // Keep the unreadable file: the next save would otherwise overwrite whatever is left in it.
        if (File.Exists(_filePath))
            PreserveCopyOfDataFile($"unreadable-{DateTime.Now:yyyyMMdd_HHmmss}");

        var restoredSongs = await _backupService.RestoreLatestBackupAsync()
                            ?? throw new InvalidOperationException("Failed to load songs and no backup is available to restore from.");

        return new SongLoadResult(restoredSongs, MigratedFrom: null, RestoredFromBackup: true);
    }

    private void PreserveCopyOfDataFile(string suffix)
    {
        var copyPath = Path.ChangeExtension(_filePath, $"{suffix}.bak");
        File.Copy(_filePath, copyPath, overwrite: true);
        _loggingService.Information($"Preserved a copy of {_saveFileName} at {copyPath}");
    }

    public async Task SaveSongAsync(Song song)
    {
        lock (_songCacheLock)
        {
            var index = _cachedSongs.FindIndex(s => s.Id == song.Id);
            if (index >= 0)
                _cachedSongs[index] = song;
            else
                _cachedSongs.Add(song);
        }

        NotifySongsUpdated();
        await WriteAndBackUpAsync();
    }

    public async Task DeleteSongAsync(Song song)
    {
        lock (_songCacheLock)
        {
            _cachedSongs.RemoveAll(s => s.Id == song.Id);
        }

        _songStateService.RemoveSongState(song.Id);
        NotifySongsUpdated();
        await WriteAndBackUpAsync();
    }

    private async Task WriteAndBackUpAsync()
    {
        await _fileWriteLock.WaitAsync();
        try
        {
            // Serialized up front so the file captures one consistent snapshot, rather than reading
            // songs that may be edited while an async write is in flight.
            var snapshot = SnapshotSongs();
            var json = JsonSerializer.SerializeToUtf8Bytes(new SongData { Songs = snapshot }, SongDataReader.JsonOptions);

            try
            {
                await AtomicFile.WriteAsync(_filePath, stream => stream.WriteAsync(json).AsTask());
            }
            catch (Exception ex)
            {
                _loggingService.Error($"Error saving songs to {_filePath}", ex);
                throw;
            }

            await TryCreateBackupAsync(snapshot);
        }
        finally
        {
            _fileWriteLock.Release();
        }
    }

    private async Task BackUpIfDueAsync()
    {
        await _fileWriteLock.WaitAsync();
        try
        {
            await TryCreateBackupAsync(SnapshotSongs());
        }
        finally
        {
            _fileWriteLock.Release();
        }
    }

    private List<Song> SnapshotSongs()
    {
        lock (_songCacheLock)
        {
            return [.. _cachedSongs];
        }
    }

    private async Task TryCreateBackupAsync(IReadOnlyList<Song> snapshot)
    {
        try
        {
            await _backupService.CreateBackupIfDueAsync(snapshot);
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to create backup", ex);
            _notificationService.ShowWarning("Your changes were saved, but the automatic backup failed.");
        }
    }

    private void NotifySongsUpdated()
    {
        lock (_songCacheLock)
        {
            _songsUpdatedSubject.OnNext([.. _cachedSongs]);
        }
    }
}
