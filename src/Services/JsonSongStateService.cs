using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class JsonSongStateService : ISongStateService, IDisposable
{
    private const string _appDataFolderName = "Rehearse";
    private const string _saveFileName = "song-state.json";
    private static readonly TimeSpan _debounceDelay = TimeSpan.FromMilliseconds(1000);

    private readonly string _filePath;
    private readonly ILoggingService _loggingService;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly BehaviorSubject<bool> _hasSavedStatesSubject = new(false);
    private readonly object _cacheLock = new();
    private readonly SemaphoreSlim _fileWriteLock = new(1, 1);

    private Dictionary<Guid, SongState> _states = [];
    private bool _isDirty;
    private CancellationTokenSource? _debounceCts;
    private bool _isDisposed;

    public IObservable<bool> HasSavedStates => _hasSavedStatesSubject.AsObservable();

    public JsonSongStateService(ILoggingService loggingService)
        : this(loggingService, GetDefaultDataDirectory())
    {
    }

    public JsonSongStateService(ILoggingService loggingService, string dataDirectory)
    {
        _loggingService = loggingService;
        Directory.CreateDirectory(dataDirectory);
        _filePath = Path.Combine(dataDirectory, _saveFileName);

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    private static string GetDefaultDataDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName);

    public async Task LoadAsync()
    {
        if (!File.Exists(_filePath))
        {
            UpdateHasSavedStates(false);
            return;
        }

        try
        {
            await using var stream = File.OpenRead(_filePath);
            var store = await JsonSerializer.DeserializeAsync<SongStateStore>(stream, _jsonOptions).ConfigureAwait(false);
            if (store == null || store.Version != SongStateStore.CurrentVersion)
            {
                _loggingService.Warning($"Unsupported or empty song state file at {_filePath}; starting fresh.");
                UpdateHasSavedStates(false);
                return;
            }

            bool hasAny;
            lock (_cacheLock)
            {
                _states = [];
                foreach (var (songId, state) in store.Songs)
                {
                    if (state != null && !state.IsEmpty)
                        _states[songId] = state.Clone();
                }

                _isDirty = false;
                hasAny = _states.Count > 0;
            }

            UpdateHasSavedStates(hasAny);
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to load song state from {_filePath}; starting fresh: {ex.Message}");
            lock (_cacheLock)
            {
                _states = [];
                _isDirty = false;
            }

            UpdateHasSavedStates(false);
        }
    }

    public SongState? GetSongState(Guid songId)
    {
        lock (_cacheLock)
        {
            return _states.TryGetValue(songId, out var state) ? state.Clone() : null;
        }
    }

    public void UpdateSongState(Guid songId, Action<SongState> mutate)
    {
        bool hasAny;
        lock (_cacheLock)
        {
            if (!_states.TryGetValue(songId, out var state))
            {
                state = new SongState();
                _states[songId] = state;
            }

            mutate(state);
            CleanEmptySubDictionaries(state);

            if (state.IsEmpty)
                _states.Remove(songId);

            _isDirty = true;
            hasAny = _states.Count > 0;
            ScheduleDebouncedWriteLocked();
        }

        UpdateHasSavedStates(hasAny);
    }

    public void RemoveSongState(Guid songId)
    {
        bool removed;
        bool hasAny;
        lock (_cacheLock)
        {
            removed = _states.Remove(songId);
            if (removed)
            {
                _isDirty = true;
                ScheduleDebouncedWriteLocked();
            }

            hasAny = _states.Count > 0;
        }

        if (removed)
            UpdateHasSavedStates(hasAny);
    }

    public void RemoveMediaState(Guid songId, Guid mediaId)
    {
        bool changed = false;
        bool hasAny;
        lock (_cacheLock)
        {
            if (_states.TryGetValue(songId, out var state))
            {
                if (state.Videos != null && state.Videos.Remove(mediaId))
                    changed = true;

                if (state.Tablatures != null && state.Tablatures.Remove(mediaId))
                    changed = true;

                if (state.SelectedTabMediaId == mediaId)
                {
                    state.SelectedTabMediaId = null;
                    changed = true;
                }

                if (state.ActiveVideoMediaId == mediaId)
                {
                    state.ActiveVideoMediaId = null;
                    changed = true;
                }

                if (state.DockedTablatureMediaId == mediaId)
                {
                    state.DockedTablatureMediaId = null;
                    changed = true;
                }

                CleanEmptySubDictionaries(state);

                if (state.IsEmpty)
                    _states.Remove(songId);

                if (changed)
                {
                    _isDirty = true;
                    ScheduleDebouncedWriteLocked();
                }
            }

            hasAny = _states.Count > 0;
        }

        if (changed)
            UpdateHasSavedStates(hasAny);
    }

    public void PruneOrphans(IEnumerable<Song> songs)
    {
        var mediaIdsBySong = songs.ToDictionary(
            s => s.Id,
            s => s.Media.Select(m => m.Id).ToHashSet());

        bool changed = false;
        bool hasAny;
        lock (_cacheLock)
        {
            foreach (var songId in _states.Keys.ToList())
            {
                if (!mediaIdsBySong.TryGetValue(songId, out var validMediaIds))
                {
                    _states.Remove(songId);
                    changed = true;
                    continue;
                }

                var state = _states[songId];
                if (state.Videos != null)
                {
                    foreach (var mediaId in state.Videos.Keys.Where(id => !validMediaIds.Contains(id)).ToList())
                    {
                        state.Videos.Remove(mediaId);
                        changed = true;
                    }
                }

                if (state.Tablatures != null)
                {
                    foreach (var mediaId in state.Tablatures.Keys.Where(id => !validMediaIds.Contains(id)).ToList())
                    {
                        state.Tablatures.Remove(mediaId);
                        changed = true;
                    }
                }

                if (state.SelectedTabMediaId is { } selectedId && !validMediaIds.Contains(selectedId))
                {
                    state.SelectedTabMediaId = null;
                    changed = true;
                }

                if (state.ActiveVideoMediaId is { } activeVideoId && !validMediaIds.Contains(activeVideoId))
                {
                    state.ActiveVideoMediaId = null;
                    changed = true;
                }

                if (state.DockedTablatureMediaId is { } dockedId && !validMediaIds.Contains(dockedId))
                {
                    state.DockedTablatureMediaId = null;
                    changed = true;
                }

                CleanEmptySubDictionaries(state);
                if (state.IsEmpty)
                {
                    _states.Remove(songId);
                    changed = true;
                }
            }

            if (changed)
            {
                _isDirty = true;
                ScheduleDebouncedWriteLocked();
            }

            hasAny = _states.Count > 0;
        }

        if (changed)
            UpdateHasSavedStates(hasAny);
    }

    public async Task FlushAsync()
    {
        byte[]? json;
        lock (_cacheLock)
        {
            CancelDebounceLocked();
            if (!_isDirty)
                return;

            json = SerializeSnapshotLocked();
            _isDirty = false;
        }

        await WriteBytesAsync(json).ConfigureAwait(false);
    }

    public void FlushSynchronously()
    {
        byte[]? json;
        lock (_cacheLock)
        {
            CancelDebounceLocked();
            if (!_isDirty)
                return;

            json = SerializeSnapshotLocked();
            _isDirty = false;
        }

        _fileWriteLock.Wait();
        try
        {
            AtomicFile.WriteAsync(_filePath, stream => stream.WriteAsync(json).AsTask()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to save song state to {_filePath}", ex);
        }
        finally
        {
            _fileWriteLock.Release();
        }
    }

    public async Task ClearAllAsync()
    {
        byte[] json;
        lock (_cacheLock)
        {
            CancelDebounceLocked();
            _states.Clear();
            _isDirty = false;
            json = SerializeSnapshotLocked();
        }

        UpdateHasSavedStates(false);
        await WriteBytesAsync(json).ConfigureAwait(false);
    }

    private void ScheduleDebouncedWriteLocked()
    {
        if (_isDisposed)
            return;

        CancelDebounceLocked();
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_debounceDelay, token).ConfigureAwait(false);
                if (!token.IsCancellationRequested)
                    await FlushAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer update or explicit flush.
            }
            catch (Exception ex)
            {
                _loggingService.Error("Failed during debounced song state write", ex);
            }
        }, CancellationToken.None);
    }

    private void CancelDebounceLocked()
    {
        var cts = _debounceCts;
        _debounceCts = null;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private byte[] SerializeSnapshotLocked()
    {
        var snapshot = new Dictionary<Guid, SongState>(_states.Count);
        foreach (var (songId, state) in _states)
        {
            var copy = state.Clone();
            if (!copy.IsEmpty)
                snapshot[songId] = copy;
        }

        var store = new SongStateStore { Songs = snapshot };
        return JsonSerializer.SerializeToUtf8Bytes(store, _jsonOptions);
    }

    private async Task WriteBytesAsync(byte[] json)
    {
        await _fileWriteLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await AtomicFile.WriteAsync(_filePath, stream => stream.WriteAsync(json).AsTask()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to save song state to {_filePath}", ex);
        }
        finally
        {
            _fileWriteLock.Release();
        }
    }

    private static void CleanEmptySubDictionaries(SongState state)
    {
        if (state.Videos != null)
        {
            foreach (var key in state.Videos.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
                state.Videos.Remove(key);

            if (state.Videos.Count == 0)
                state.Videos = null;
        }

        if (state.Tablatures != null)
        {
            foreach (var key in state.Tablatures.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
                state.Tablatures.Remove(key);

            if (state.Tablatures.Count == 0)
                state.Tablatures = null;
        }
    }

    private void UpdateHasSavedStates(bool hasAny)
    {
        if (_hasSavedStatesSubject.Value != hasAny)
            _hasSavedStatesSubject.OnNext(hasAny);
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        FlushSynchronously();
        _hasSavedStatesSubject.Dispose();
        _fileWriteLock.Dispose();
    }
}
