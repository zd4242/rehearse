using System.Collections.ObjectModel;
using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Archived;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class JsonSongDataService : ISongDataService
{
    private const string _appDataFolderName = "Rehearse";
    private const string _saveFileName = "songs.json";

    private readonly BehaviorSubject<IReadOnlyList<Song>> _songsUpdatedSubject;

    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IBackupService _backupService;
    private readonly IMediaLinkService _mediaLinkService;
    private List<Song> _cachedSongs = [];
    private readonly object _songCacheLock = new();
    private readonly System.Threading.SemaphoreSlim _fileWriteLock = new(1, 1);

    public IObservable<IReadOnlyList<Song>> SongsUpdated => _songsUpdatedSubject.AsObservable();

    public JsonSongDataService(
        INotificationService notificationService,
        ILoggingService loggingService,
        IBackupService backupService,
        IMediaLinkService mediaLinkService)
    {
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName
        );

        Directory.CreateDirectory(appDataPath);

        _filePath = Path.Combine(appDataPath, _saveFileName);
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        _notificationService = notificationService;
        _loggingService = loggingService;
        _backupService = backupService;
        _mediaLinkService = mediaLinkService;
        _songsUpdatedSubject = new BehaviorSubject<IReadOnlyList<Song>>([]);
    }

    public async Task<IEnumerable<Song>> LoadSongsAsync()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var (version, needsMigration) = await LoadAndMigrateSongsFromFile();

                var hadEmptyMediaIds = AssignMissingMediaIds(_cachedSongs);

                if (needsMigration || hadEmptyMediaIds)
                {
                    await SaveToFileAsync();
                    _notificationService.ShowInformation($"Migrated {_cachedSongs.Count} songs to new version {version} format.");
                }

                await _backupService.CreateBackupAsync(_cachedSongs);
            }
            else
            {
                _cachedSongs = [];
            }

            _mediaLinkService.WireLinkedPairs(_cachedSongs);
            NotifySongsUpdated();
            _notificationService.ShowInformation($"Loaded {_cachedSongs.Count} songs.");
            return _cachedSongs;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error loading songs: {ex.Message}", ex);
            return await AttemptRestoreFromBackup();
        }
    }

    private async Task<(SongVersion version, bool needsMigration)> LoadAndMigrateSongsFromFile()
    {
        await using var stream = File.OpenRead(_filePath);
        using var doc = await JsonDocument.ParseAsync(stream);

        var version = DetermineVersion(doc);

        stream.Position = 0;

        switch (version)
        {
            case SongVersion.V1:
                _cachedSongs = await LoadV1Format(stream, doc);
                return (SongVersion.V3, true);

            case SongVersion.V2:
                _cachedSongs = await LoadV2FormatWithV3Migration(stream);
                return (SongVersion.V3, true);

            case SongVersion.V3:
                var data = await JsonSerializer.DeserializeAsync<SongData>(stream, _jsonOptions);
                _cachedSongs = data?.Songs ?? [];
                return (version, false);

            default:
                throw new NotSupportedException($"Unsupported data format version: {version}");
        }
    }

    // V2 stored loop sections as `LoopSections: [...]` on each VideoMediaBase. V3 stores them as
    // `Items: [...]` of polymorphic ILoopItem. We rewrite the JSON tree before deserialization
    // so the polymorphic deserializer sees `Items` with a `$type` discriminator on each section.
    private async Task<List<Song>> LoadV2FormatWithV3Migration(Stream stream)
    {
        var node = await JsonNode.ParseAsync(stream);
        if (node is null)
            return [];

        RewriteV2LoopSectionsToV3Items(node);

        var migratedJson = node.ToJsonString();
        var data = JsonSerializer.Deserialize<SongData>(migratedJson, _jsonOptions);
        return data?.Songs ?? [];
    }

    private static void RewriteV2LoopSectionsToV3Items(JsonNode root)
    {
        // Recursively find any "LoopSections" array and convert it to an "Items" array of
        // discriminated sections. Case-insensitive lookup because _jsonOptions is too.
        foreach (var match in FindPropertiesNamed(root, "LoopSections").ToList())
        {
            var (parent, value) = match;
            if (value is not JsonArray legacy)
                continue;

            var items = new JsonArray();
            foreach (var entry in legacy.ToList())
            {
                if (entry is null) continue;
                entry.Parent?.AsArray().Remove(entry);
                if (entry is JsonObject obj && !obj.ContainsKey("$type"))
                {
                    // Polymorphic discriminator must be first per STJ requirement.
                    var rebuilt = new JsonObject { ["$type"] = "section" };
                    foreach (var kvp in obj.ToList())
                    {
                        var v = kvp.Value;
                        obj.Remove(kvp.Key);
                        rebuilt[kvp.Key] = v;
                    }
                    items.Add(rebuilt);
                }
                else
                {
                    items.Add(entry);
                }
            }

            parent.Remove("LoopSections");
            parent["Items"] = items;
        }
    }

    private static IEnumerable<(JsonObject Parent, JsonNode? Value)> FindPropertiesNamed(JsonNode node, string name)
    {
        if (node is JsonObject obj)
        {
            foreach (var kvp in obj.ToList())
            {
                if (string.Equals(kvp.Key, name, StringComparison.OrdinalIgnoreCase))
                    yield return (obj, kvp.Value);

                if (kvp.Value is not null)
                    foreach (var inner in FindPropertiesNamed(kvp.Value, name))
                        yield return inner;
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
            {
                if (child is not null)
                    foreach (var inner in FindPropertiesNamed(child, name))
                        yield return inner;
            }
        }
    }


    private static SongVersion DetermineVersion(JsonDocument doc)
    {
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty(nameof(SongData.Version), out var versionProp)
            && versionProp.TryGetInt32(out var versionInt)
            && Enum.IsDefined(typeof(SongVersion), versionInt))
        {
            return (SongVersion)versionInt;
        }

        return SongVersion.V1; // original unversioned format
    }

    private async Task<List<Song>> LoadV1Format(Stream stream, JsonDocument doc)
    {
        List<OldV1Song> oldSongs;

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            oldSongs = await JsonSerializer.DeserializeAsync<List<OldV1Song>>(stream, _jsonOptions) ?? [];
        }
        else
        {
            var oldData = await JsonSerializer.DeserializeAsync<OldV1SongData>(stream, _jsonOptions);
            oldSongs = oldData?.Songs ?? [];
        }

        return MigrateFromV1ToV2(oldSongs);
    }

    private async Task<IEnumerable<Song>> AttemptRestoreFromBackup()
    {
        try
        {
            var backups = await _backupService.GetAvailableBackupsAsync();
            if (backups.Count == 0)
            {
                throw new InvalidOperationException("No backups available for restore");
            }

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
        catch (Exception backupEx)
        {
            _loggingService.Error("Failed to restore from backup", backupEx);
        }

        throw new InvalidOperationException("Failed to load songs and restore from backup");
    }

    public async Task SaveSongAsync(Song song, bool showSuccessNotification = true)
    {
        try
        {
            lock (_songCacheLock)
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
        lock (_songCacheLock)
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
        await _fileWriteLock.WaitAsync();
        try
        {
            List<Song> songsToSave;
            lock (_songCacheLock)
            {
                songsToSave = [.. _cachedSongs];
            }

            var dataFile = new SongData
            {
                Songs = songsToSave
            };

            using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, dataFile, _jsonOptions);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error saving songs: {ex.Message}", ex);
            throw;
        }
        finally
        {
            _fileWriteLock.Release();
        }
    }

    private static bool AssignMissingMediaIds(IEnumerable<Song> songs)
    {
        var changed = false;
        foreach (var media in songs.SelectMany(s => s.Media).Where(m => m.Id == Guid.Empty))
        {
            media.Id = Guid.NewGuid();
            changed = true;
        }
        return changed;
    }

    private void NotifySongsUpdated()
    {
        lock (_songCacheLock)
        {
            _songsUpdatedSubject.OnNext([.. _cachedSongs]);
        }
    }

    private static List<Song> MigrateFromV1ToV2(List<OldV1Song> oldSongs)
    {
        return oldSongs.Select(old => new Song
        {
            Id = old.Id,
            Title = old.Title,
            Artist = old.Artist,
            Notes = old.Notes,
            DateAdded = old.DateAdded,
            LastPracticed = old.LastPracticed,
            IsFavorite = old.IsFavorite,
            Tags = new ObservableCollection<string>(old.Tags),
            Media = new ObservableCollection<MediaBase>(CreateMediaFromOldV1Song(old))
        }).ToList();
    }

    private static List<MediaBase> CreateMediaFromOldV1Song(OldV1Song oldSong)
    {
        var media = new List<MediaBase>();

        // Create YouTube media if URL exists
        if (!string.IsNullOrEmpty(oldSong.YouTubeUrl))
        {
            media.Add(new YouTubeVideoMedia
            {
                Id = Guid.NewGuid(),
                YouTubeUrl = oldSong.YouTubeUrl,
                Items = new ObservableCollection<ILoopItem>(oldSong.LoopSections.Cast<ILoopItem>())
            });
        }

        // Create Tablature media if images exist
        if (oldSong.ImageIds.Any())
        {
            media.Add(new TablatureMedia
            {
                Id = Guid.NewGuid(),
                ImageIds = new ObservableCollection<Guid>(oldSong.ImageIds)
            });
        }

        return media;
    }
}