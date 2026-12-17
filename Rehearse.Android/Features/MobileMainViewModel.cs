using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Mobile.Features.SongDetail;
using Rehearse.Mobile.Features.SongList;
using Rehearse.Mobile.Features.Sync;
using Rehearse.Mobile.Services;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using Rehearse.Sync;

namespace Rehearse.Mobile.Features;

public sealed class MobileMainViewModel : ViewModelBase
{
    private readonly MobileLibraryRepository _repository;
    private readonly MobileStateStore _stateStore;
    private readonly LibrarySyncService _syncService;
    private readonly IMobilePlatformServices _platformServices;
    private readonly ILoggingService _loggingService;
    private readonly MobileSongListViewModel _songListViewModel;
    private readonly SerialDisposable _activeScreenSub = new();

    private CancellationTokenSource? _quickSyncCts;

    [Reactive] public ViewModelBase CurrentPage { get; private set; }
    [Reactive] public bool IsFullBleedView { get; private set; }

    public MobileMainViewModel(
        MobileLibraryRepository repository,
        MobileStateStore stateStore,
        LibrarySyncService syncService,
        IMobilePlatformServices platformServices,
        ILoggingService loggingService)
    {
        _repository = repository;
        _stateStore = stateStore;
        _syncService = syncService;
        _platformServices = platformServices;
        _loggingService = loggingService;

        _songListViewModel = new MobileSongListViewModel(repository, stateStore).DisposeWith(Disposables);
        CurrentPage = _songListViewModel;
        _activeScreenSub.DisposeWith(Disposables);

        _songListViewModel.SongSelected
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(OpenSong)
            .DisposeWith(Disposables);

        _songListViewModel.OpenSyncRequested
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => OpenSyncScreen())
            .DisposeWith(Disposables);

        _songListViewModel.QuickSyncRequested
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => StartQuickSync())
            .DisposeWith(Disposables);

        _platformServices.HardwareBackRequested += HandleHardwareBack;
        _ = _repository.ReloadAsync();
    }

    private void OpenSong(Song song)
    {
        DisposeTransientCurrentPage();

        var detailVm = new MobileSongDetailViewModel(song, _repository, _stateStore, _platformServices);
        _activeScreenSub.Disposable = detailVm.NavigateBack
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ReturnToSongList());

        _platformServices.SetKeepScreenOn(true);
        IsFullBleedView = true;
        CurrentPage = detailVm;
    }

    private void OpenSyncScreen(string? initialMessage = null)
    {
        DisposeTransientCurrentPage();

        var syncVm = new MobileSyncViewModel(
            _stateStore,
            _repository,
            _syncService,
            _platformServices,
            _loggingService,
            initialMessage);

        _activeScreenSub.Disposable = syncVm.NavigateBack
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ReturnToSongList());

        _platformServices.SetKeepScreenOn(false);
        _platformServices.SetImmersiveMode(false);
        IsFullBleedView = false;
        CurrentPage = syncVm;
    }

    private void ReturnToSongList()
    {
        DisposeTransientCurrentPage();
        _platformServices.SetKeepScreenOn(false);
        _platformServices.SetImmersiveMode(false);
        IsFullBleedView = false;
        CurrentPage = _songListViewModel;
    }

    private void DisposeTransientCurrentPage()
    {
        _activeScreenSub.Disposable = Disposable.Empty;
        if (!ReferenceEquals(CurrentPage, _songListViewModel))
            CurrentPage.Dispose();
    }

    private bool HandleHardwareBack()
    {
        if (CurrentPage is MobileSongDetailViewModel detailVm)
            return detailVm.HandleHardwareBack();

        if (!ReferenceEquals(CurrentPage, _songListViewModel))
        {
            ReturnToSongList();
            return true;
        }

        return false;
    }

    private void StartQuickSync() => _ = RunQuickSyncAsync();

    private async Task RunQuickSyncAsync()
    {
        if (!_stateStore.IsPaired)
        {
            OpenSyncScreen();
            return;
        }

        _songListViewModel.IsQuickSyncing = true;
        _songListViewModel.SyncToastMessage = null;
        _songListViewModel.QuickSyncProgress = 0;
        _songListViewModel.QuickSyncStatus = "Connecting to desktop...";

        _quickSyncCts?.Cancel();
        _quickSyncCts?.Dispose();
        _quickSyncCts = new CancellationTokenSource();
        var ct = _quickSyncCts.Token;

        try
        {
            var progress = new Progress<SyncProgress>(p =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _songListViewModel.QuickSyncStatus = p.StatusText;
                    _songListViewModel.QuickSyncProgress = p.Fraction;
                });
            });

            using var source = new LanSyncSource(
                _stateStore.Current.PairedServerUrl!,
                _stateStore.Current.BearerToken!);

            var result = await _syncService.SyncAsync(source, progress, ct);
            _stateStore.Update(s => s.LastSyncedAtUtc = result.CompletedAtUtc);
            await _repository.ReloadAsync();

            _songListViewModel.SyncToastMessage = result.ImagesDownloaded > 0 || result.SongsUpdated || result.ImagesDeleted > 0
                ? $"Synced {result.SongCount} songs ({result.ImagesDownloaded} new pages)."
                : "Library is up to date.";
        }
        catch (SyncUnauthorizedException ex)
        {
            _stateStore.Update(s =>
            {
                s.BearerToken = null;
                s.PairedServerUrl = null;
                s.PairedServerId = null;
                s.PairedServerName = null;
            });
            OpenSyncScreen($"{ex.Message} Pair again with a fresh 6-digit PIN.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Quick sync failed: {ex.Message}");
            _songListViewModel.SyncToastMessage = "Could not reach desktop PC. Open Mobile Sync on Desktop and tap the gear icon if your IP changed.";
        }
        finally
        {
            _songListViewModel.IsQuickSyncing = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _platformServices.HardwareBackRequested -= HandleHardwareBack;
            _platformServices.SetKeepScreenOn(false);
            _platformServices.SetImmersiveMode(false);
            _quickSyncCts?.Cancel();
            _quickSyncCts?.Dispose();
            DisposeTransientCurrentPage();
        }

        base.Dispose(disposing);
    }
}
