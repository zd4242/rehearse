using System.IO;
using System.Text.Json;
using Rehearse.Enums;
using Rehearse.Services;
using Rehearse.Services.Contracts;

namespace Rehearse.Mobile.Services;

public sealed class MobileAppState
{
    public string? PairedServerUrl { get; set; }
    public string? PairedServerName { get; set; }
    public Guid? PairedServerId { get; set; }
    public string? BearerToken { get; set; }
    public DateTimeOffset? LastSyncedAtUtc { get; set; }

    public bool TabsOnlyFilter { get; set; }
    public bool ShowFavoritesFirst { get; set; } = true;
    public SongSortOption SortOption { get; set; } = SongSortOption.LastPracticed;
    public bool SortDescending { get; set; } = true;

    public Dictionary<Guid, MobileTabViewState> TabStates { get; set; } = [];
}

public sealed class MobileTabViewState
{
    public double ScrollFraction { get; set; }
    public double Zoom { get; set; } = 1.0;
}

public sealed class MobileStateStore
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _statePath;
    private readonly ILoggingService _loggingService;
    private readonly object _gate = new();

    public MobileAppState Current { get; private set; } = new();

    public bool IsPaired =>
        !string.IsNullOrWhiteSpace(Current.PairedServerUrl)
        && !string.IsNullOrWhiteSpace(Current.BearerToken);

    public MobileStateStore(AppDataPaths paths, ILoggingService loggingService)
    {
        Directory.CreateDirectory(paths.RootDirectory);
        _statePath = Path.Combine(paths.RootDirectory, "mobile-state.json");
        _loggingService = loggingService;
        Load();
    }

    public void Update(Action<MobileAppState> mutate)
    {
        lock (_gate)
        {
            mutate(Current);
            SaveLocked();
        }
    }

    private void Load()
    {
        if (!File.Exists(_statePath))
            return;

        try
        {
            var json = File.ReadAllText(_statePath);
            var loaded = JsonSerializer.Deserialize<MobileAppState>(json, _jsonOptions);
            if (loaded != null)
                Current = loaded;
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Could not read mobile state file: {ex.Message}");
        }
    }

    private void SaveLocked()
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Current, _jsonOptions);
            AtomicFile.Write(_statePath, stream => stream.Write(bytes, 0, bytes.Length));
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Could not save mobile state file: {ex.Message}");
        }
    }
}
