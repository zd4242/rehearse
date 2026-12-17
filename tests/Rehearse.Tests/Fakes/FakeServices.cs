using System.IO;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using Avalonia.Platform.Storage;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Tests.Fakes;

public sealed class FakeSettingsService : ISettingsService
{
    private readonly BehaviorSubject<AppSettings> _settings = new(new AppSettings());

    public AppSettings Current => _settings.Value;
    public IObservable<AppSettings> SettingsChanged => _settings;

    public void Update(Action<AppSettings> mutate)
    {
        mutate(Current);
        _settings.OnNext(Current);
    }

    public Task LoadAsync() => Task.CompletedTask;

    public void FlushSynchronously() { }
}

public sealed class FakeLoggingService : ILoggingService
{
    public void Log(LogLevel level, string message) { }
    public void Log(LogLevel level, string message, Exception exception) { }
    public void Debug(string message) { }
    public void Information(string message) { }
    public void Warning(string message) { }
    public void Error(string message) { }
    public void Error(string message, Exception exception) { }
}

public sealed class FakeSongStateService : ISongStateService
{
    private readonly Dictionary<Guid, SongState> _states = [];
    private readonly BehaviorSubject<bool> _hasSavedStates = new(false);

    public IObservable<bool> HasSavedStates => _hasSavedStates;

    public Task LoadAsync() => Task.CompletedTask;

    public SongState? GetSongState(Guid songId) =>
        _states.TryGetValue(songId, out var state) ? state.Clone() : null;

    public void UpdateSongState(Guid songId, Action<SongState> mutate)
    {
        if (!_states.TryGetValue(songId, out var state))
        {
            state = new SongState();
            _states[songId] = state;
        }

        mutate(state);
        if (state.IsEmpty)
            _states.Remove(songId);

        _hasSavedStates.OnNext(_states.Count > 0);
    }

    public void RemoveSongState(Guid songId)
    {
        _states.Remove(songId);
        _hasSavedStates.OnNext(_states.Count > 0);
    }

    public void RemoveMediaState(Guid songId, Guid mediaId)
    {
        if (_states.TryGetValue(songId, out var state))
        {
            state.Videos?.Remove(mediaId);
            state.Tablatures?.Remove(mediaId);
        }
    }

    public void PruneOrphans(IEnumerable<Song> songs) { }
    public Task FlushAsync() => Task.CompletedTask;
    public void FlushSynchronously() { }

    public Task ClearAllAsync()
    {
        _states.Clear();
        _hasSavedStates.OnNext(false);
        return Task.CompletedTask;
    }
}

public sealed class FakeModalService : IModalService
{
    public void ShowModal(ViewModelBase viewModel) { }
    public void CloseModal() { }
    public bool IsModalOpen => false;
    public IObservable<ViewModelBase> ShowModalObservable => Observable.Empty<ViewModelBase>();
    public IObservable<Unit> CloseModalObservable => Observable.Empty<Unit>();
    public IObservable<bool> IsModalOpenObservable => Observable.Return(false);
}

public sealed class FakeNotificationService : INotificationService
{
    public IObservable<Rehearse.Services.Contracts.Notification> Notifications =>
        Observable.Empty<Rehearse.Services.Contracts.Notification>();
    public void Show(string message, NotificationSeverity severity = NotificationSeverity.Info, TimeSpan? duration = null) { }
    public void ShowInformation(string message, TimeSpan? duration = null) { }
    public void ShowSuccess(string message, TimeSpan? duration = null) { }
    public void ShowError(string message, TimeSpan? duration = null) { }
    public void ShowError(string message, Exception exception) { }
    public void ShowWarning(string message, TimeSpan? duration = null) { }
}


public sealed class FakeBackupService : IBackupService
{
    public string BackupDirectory { get; init; } = string.Empty;
    public Task CreateBackupIfDueAsync(IReadOnlyList<Song> songs) => Task.CompletedTask;
    public Task<List<Song>?> RestoreLatestBackupAsync() => Task.FromResult<List<Song>?>(null);
    public IReadOnlyList<FileInfo> GetBackupsNewestFirst() => [];
    public int PruneBackups(int keepCount) => 0;

    public Task<string?> CreatePreUpdateBackupAsync(string fromVersion, string toVersion) => Task.FromResult<string?>(null);
    public IReadOnlyList<PreUpdateBackupInfo> GetPreUpdateBackupsNewestFirst() => [];
}

public sealed class FakeYouTubeVideoDownloaderService : IYouTubeVideoDownloaderService
{
    public Task<StreamManifest?> GetStreamManifestAsync(string videoUrl) => Task.FromResult<StreamManifest?>(null);
    public Task<IVideo?> GetVideoInfoAsync(string videoUrl) => Task.FromResult<IVideo?>(null);
    public Task DownloadAndMuxVideoAsync(
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        Guid videoId,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DownloadVideoStreamAsync(
        IVideoStreamInfo videoStream,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class FakeStorageAnalysisService : IStorageAnalysisService
{
    public Task<StorageSnapshot> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new StorageSnapshot(
            "", "", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], [], [], [], 0));

    public Task<StorageCleanupResult> DeleteOrphanedFilesAsync(IEnumerable<OrphanedFileInfo> files) =>
        Task.FromResult(new StorageCleanupResult(0, 0, 0));

    public Task<long> ClearCacheAsync(CacheCategory category) => Task.FromResult(0L);
    public long ClearVideoCache(Guid videoId) => 0;
    public long ClearSongCache(Song song) => 0;
    public Task<long> DeleteLocalVideoAsync(Song song, LocalVideoMedia localVideo) => Task.FromResult(0L);
    public Task<long> SwitchLocalVideoToYouTubeAsync(Song song, LocalVideoMedia localVideo, string youTubeUrl) => Task.FromResult(0L);
    public Task<long> DeleteTablatureAsync(Song song, TablatureMedia tablature) => Task.FromResult(0L);
    public Task<long> DeleteSongAsync(Song song) => Task.FromResult(0L);
}

public sealed class FakeVideoOptimizationService : IVideoOptimizationService
{
    public Task<VideoOptimizationResult> ReplaceFromYouTubeAsync(
        Song song, LocalVideoMedia localVideo, string youTubeUrl, IVideoStreamInfo videoStream, IAudioStreamInfo audioStream,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new VideoOptimizationResult(VideoOptimizationOutcome.Succeeded, 0, 0));

    public Task<VideoOptimizationResult> TranscodeLocallyAsync(
        Song song, LocalVideoMedia localVideo, int? maxHeight, VideoTranscodePreset preset,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new VideoOptimizationResult(VideoOptimizationOutcome.Succeeded, 0, 0));

    public Task<BatchOptimizeSummary> OptimizeBatchAsync(
        IReadOnlyList<BatchOptimizeItem> items, int maxHeight, VideoTranscodePreset preset,
        Func<Guid, Task>? prepareForSongModificationAsync = null,
        IProgress<BatchOptimizeProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BatchOptimizeSummary(0, 0, 0, false, 0));
}

public sealed class FakeFfmpegPathService : IFfmpegPathService
{
    public string FfmpegPath => "ffmpeg";
    public string FfprobePath => "ffprobe";
    public string BinaryFolder => string.Empty;
    public FfmpegStatus Status { get; set; } = new(true, true, FfmpegSource.SystemPath, "ffmpeg", "ffprobe", "ffmpeg version 7.0");
    public Task<FfmpegStatus> CheckStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Status);
}

public sealed class FakeFilePickerService : IFilePickerService
{
    public Task<IStorageFile?> OpenVideoFilePickerAsync() => Task.FromResult<IStorageFile?>(null);
    public Task<string?> OpenFolderPickerAsync(string title) => Task.FromResult<string?>(null);
}

public sealed class FakeAppUpdateService : IAppUpdateService
{
    public bool IsInstalled { get; set; } = true;
    public string? CurrentVersion { get; set; } = "1.0.0";
    public string Edition { get; set; } = "Standard";
    public string? PendingVersion { get; set; }

    public AvailableAppUpdate? NextCheckResult { get; set; }
    public Exception? NextCheckException { get; set; }
    public Exception? NextDownloadException { get; set; }
    public int CheckCalls { get; private set; }
    public int DownloadCalls { get; private set; }
    public bool RestartRequested { get; private set; }

    public Task<AvailableAppUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        CheckCalls++;
        if (NextCheckException is not null)
            throw NextCheckException;

        return Task.FromResult(NextCheckResult);
    }

    public async Task DownloadAsync(AvailableAppUpdate update, IProgress<int>? progress, CancellationToken cancellationToken = default)
    {
        DownloadCalls++;
        cancellationToken.ThrowIfCancellationRequested();
        if (NextDownloadException is not null)
            throw NextDownloadException;

        progress?.Report(50);
        progress?.Report(100);
        PendingVersion = update.Version;
        await Task.CompletedTask;
    }

    public void RestartAfterExit(bool restart = true) => RestartRequested = restart;
}

public sealed class FakeMobileSyncServer : IMobileSyncServer
{
    private readonly BehaviorSubject<MobileSyncServerState> _state = new(
        new MobileSyncServerState(false, 47832, [], null, null, "Off", null));

    public MobileSyncServerState CurrentState => _state.Value;
    public IObservable<MobileSyncServerState> StateChanged => _state;

    public void Start(bool enablePairing = false) { }
    public void Stop() { }
    public string StartPairingWindow(TimeSpan? duration = null) => "123456";
    public void CancelPairingWindow() { }
    public Task RevokeDeviceAsync(Guid deviceId) => Task.CompletedTask;
    public void Dispose() => _state.Dispose();
}
