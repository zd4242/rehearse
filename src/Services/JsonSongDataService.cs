using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class JsonSongDataService : ISongDataService
{
    private readonly BehaviorSubject<IReadOnlyList<Song>> _songsUpdatedSubject;

    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IBackupService _backupService;
    private List<Song> _cachedSongs = [];
    private readonly object _lock = new();
    private const string AppDataFolderName = "SongLibrary";
    private const string SaveFileName = "songs.json";

    public IObservable<IReadOnlyList<Song>> SongsUpdated => _songsUpdatedSubject.AsObservable();

    public JsonSongDataService(
        INotificationService notificationService,
        ILoggingService loggingService,
        IBackupService backupService)
    {
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDataFolderName
        );

        Directory.CreateDirectory(appDataPath);

        _filePath = Path.Combine(appDataPath, SaveFileName);
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        _notificationService = notificationService;
        _loggingService = loggingService;
        _backupService = backupService;
        _songsUpdatedSubject = new BehaviorSubject<IReadOnlyList<Song>>([]);
    }

    public async Task<IEnumerable<Song>> LoadSongsAsync()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                _cachedSongs = [];
            }
            else
            {
                using var stream = File.OpenRead(_filePath);
                _cachedSongs = await JsonSerializer.DeserializeAsync<List<Song>>(stream, _jsonOptions) ?? new List<Song>();

                // Create backup on application startup
                await _backupService.CreateBackupAsync(_cachedSongs);
            }

            NotifySongsUpdated();

            _notificationService.ShowInformation($"Loaded {_cachedSongs.Count} songs.");
            return _cachedSongs;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error loading songs: {ex.Message}", ex);

            // Attempt to restore from most recent backup on error
            try
            {
                var backups = await _backupService.GetAvailableBackupsAsync();
                if (backups.Any())
                {
                    var mostRecentBackup = backups.OrderByDescending(x => x.Value).First();
                    var restoredSongs = await _backupService.RestoreFromBackupAsync(mostRecentBackup.Key);

                    if (restoredSongs != null)
                    {
                        _cachedSongs = [.. restoredSongs];
                        NotifySongsUpdated();

                        _notificationService.ShowWarning($"Restored {_cachedSongs.Count} songs from backup.");
                        return _cachedSongs;
                    }
                }
            }
            catch (Exception backupEx)
            {
                _loggingService.Error("Failed to restore from backup", backupEx);
            }

            throw;
        }
    }

    public async Task SaveSongAsync(Song song, bool showSuccessNotification = true)
    {
        try
        {
            lock (_lock)
            {
                var existingSong = _cachedSongs.FirstOrDefault(s => s.Id == song.Id);
                if (existingSong != null)
                {
                    var index = _cachedSongs.IndexOf(existingSong);
                    _cachedSongs[index] = song;
                }
                else
                {
                    _cachedSongs.Add(song);
                }
            }

            NotifySongsUpdated();
            await SaveToFileAsync();

            // Create backup after successful save
            await _backupService.CreateBackupAsync(_cachedSongs);

            if (showSuccessNotification)
                _notificationService.ShowInformation("Song saved successfully.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to save song: {ex.Message}");
            throw;
        }
    }

    public async Task DeleteSongAsync(Song song)
    {
        lock (_lock)
        {
            _cachedSongs.RemoveAll(s => s.Id == song.Id);
        }

        NotifySongsUpdated();
        await SaveToFileAsync();
        _notificationService.ShowInformation("Song deleted successfully.");
    }

    public Task<Song?> GetSongByIdAsync(Guid id)
    {
        return Task.FromResult(_cachedSongs.FirstOrDefault(s => s.Id == id));
    }

    private async Task SaveToFileAsync()
    {
        try
        {
            List<Song> songsToSave;
            lock (_lock)
            {
                songsToSave = [.. _cachedSongs];
            }

            using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, songsToSave, _jsonOptions);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error saving songs: {ex.Message}", ex);
            throw;
        }
    }

    private void NotifySongsUpdated()
    {
        lock (_lock)
        {
            _songsUpdatedSubject.OnNext([.. _cachedSongs]);
        }
    }
}