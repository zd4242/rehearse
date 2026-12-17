using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Windows.Input;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Mobile.Services;
using Rehearse.Services.Contracts;
using Rehearse.Sync;

namespace Rehearse.Mobile.Features.Sync;

public sealed class DiscoveredServerItemViewModel : ReactiveObject
{
    public Guid ServerId { get; }
    public string HostName { get; }
    public string AddressText { get; }
    public string BaseUrl { get; }

    public DiscoveredServerItemViewModel(DiscoveredLanServer server)
    {
        ServerId = server.ServerId;
        HostName = server.HostName;
        AddressText = $"{server.IpAddress}:{server.HttpPort}";
        BaseUrl = server.BaseUrl;
    }
}

public sealed class MobileSyncViewModel : ViewModelBase
{
    private readonly MobileStateStore _stateStore;
    private readonly MobileLibraryRepository _repository;
    private readonly LibrarySyncService _syncService;
    private readonly IMobilePlatformServices _platformServices;
    private readonly ILoggingService _loggingService;
    private readonly Subject<Unit> _navigateBack = new();
    private readonly CancellationTokenSource _discoveryCts = new();
    private readonly LanDiscoveryListener _discoveryListener = new();
    private CancellationTokenSource? _activeOpCts;

    public ObservableCollection<DiscoveredServerItemViewModel> DiscoveredServers { get; } = [];

    [Reactive] public bool IsPaired { get; private set; }
    [Reactive] public string PairedServerName { get; private set; } = string.Empty;
    [Reactive] public string PairedServerUrl { get; private set; } = string.Empty;
    [Reactive] public string LastSyncedText { get; private set; } = "Never synced";
    [Reactive] public string CacheStatsText { get; private set; } = string.Empty;

    [Reactive] public string ManualServerAddress { get; set; } = string.Empty;
    [Reactive] public string PairingPin { get; set; } = string.Empty;
    [Reactive] public bool IsBusy { get; private set; }
    [Reactive] public string ProgressText { get; private set; } = string.Empty;
    [Reactive] public double ProgressFraction { get; private set; }
    [Reactive] public string? StatusBanner { get; private set; }
    [Reactive] public string? ErrorMessage { get; private set; }
    [Reactive] public bool HasDiscoveredServers { get; private set; }

    public IObservable<Unit> NavigateBack => _navigateBack.AsObservable();

    public ICommand BackCommand { get; }
    public ICommand SelectDiscoveredServerCommand { get; }
    public ICommand PairAndSyncCommand { get; }
    public ICommand SyncNowCommand { get; }
    public ICommand ForgetServerCommand { get; }

    public MobileSyncViewModel(
        MobileStateStore stateStore,
        MobileLibraryRepository repository,
        LibrarySyncService syncService,
        IMobilePlatformServices platformServices,
        ILoggingService loggingService,
        string? initialMessage = null)
    {
        _stateStore = stateStore;
        _repository = repository;
        _syncService = syncService;
        _platformServices = platformServices;
        _loggingService = loggingService;
        ErrorMessage = initialMessage;

        BackCommand = ReactiveCommand.Create(() => _navigateBack.OnNext(Unit.Default));

        SelectDiscoveredServerCommand = ReactiveCommand.Create<DiscoveredServerItemViewModel>(server =>
        {
            ManualServerAddress = server.AddressText;
            ErrorMessage = null;
        });

        var notBusy = this.WhenAnyValue(x => x.IsBusy).Select(b => !b);
        PairAndSyncCommand = ReactiveCommand.CreateFromTask(PairAndSyncAsync, notBusy);
        SyncNowCommand = ReactiveCommand.CreateFromTask(SyncPairedServerAsync, notBusy);
        ForgetServerCommand = ReactiveCommand.Create(ForgetServer, notBusy);

        RefreshStateSummary();
        StartDiscovery();
    }

    private void StartDiscovery()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _discoveryListener.ListenAsync(OnServerDiscovered, _discoveryCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _loggingService.Warning($"LAN discovery listener stopped: {ex.Message}");
            }
        });
    }

    private void OnServerDiscovered(DiscoveredLanServer server)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_discoveryCts.IsCancellationRequested)
                return;

            var existingIndex = -1;
            for (var i = 0; i < DiscoveredServers.Count; i++)
            {
                if (DiscoveredServers[i].ServerId == server.ServerId)
                {
                    existingIndex = i;
                    break;
                }
            }

            var item = new DiscoveredServerItemViewModel(server);
            if (existingIndex >= 0)
                DiscoveredServers[existingIndex] = item;
            else
                DiscoveredServers.Add(item);

            HasDiscoveredServers = DiscoveredServers.Count > 0;

            if (string.IsNullOrWhiteSpace(ManualServerAddress))
                ManualServerAddress = item.AddressText;

            // If our paired PC's LAN IP changed via DHCP, update its saved URL automatically.
            if (_stateStore.Current.PairedServerId == server.ServerId
                && !string.Equals(_stateStore.Current.PairedServerUrl, server.BaseUrl, StringComparison.OrdinalIgnoreCase))
            {
                _stateStore.Update(s =>
                {
                    s.PairedServerUrl = server.BaseUrl;
                    s.PairedServerName = server.HostName;
                });
                RefreshStateSummary();
            }
        });
    }

    private async Task PairAndSyncAsync()
    {
        ErrorMessage = null;
        StatusBanner = null;

        if (string.IsNullOrWhiteSpace(ManualServerAddress))
        {
            ErrorMessage = "Select a discovered PC or enter its IP:Port (shown in Desktop Rehearse's Sync dialog).";
            return;
        }

        var normalizedPin = new string(PairingPin.Where(char.IsDigit).ToArray());
        if (normalizedPin.Length != 6)
        {
            ErrorMessage = "Enter the 6-digit pairing PIN shown on Desktop Rehearse.";
            return;
        }

        IsBusy = true;
        ProgressFraction = 0;
        ProgressText = "Pairing with desktop...";

        _activeOpCts?.Cancel();
        _activeOpCts?.Dispose();
        _activeOpCts = new CancellationTokenSource();
        var ct = _activeOpCts.Token;

        try
        {
            var baseUrl = LanSyncSource.NormalizeBaseUrl(ManualServerAddress);
            var pair = await LanSyncSource.PairAsync(baseUrl, normalizedPin, _platformServices.DeviceName, cancellationToken: ct);

            _stateStore.Update(state =>
            {
                state.PairedServerUrl = baseUrl;
                state.PairedServerName = pair.HostName;
                state.PairedServerId = pair.ServerId;
                state.BearerToken = pair.Token;
            });

            PairingPin = string.Empty;
            RefreshStateSummary();

            await RunSyncCoreAsync(baseUrl, pair.Token, ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _loggingService.Error("Pairing failed.", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SyncPairedServerAsync()
    {
        if (!_stateStore.IsPaired)
            return;

        ErrorMessage = null;
        StatusBanner = null;
        IsBusy = true;
        ProgressFraction = 0;
        ProgressText = "Connecting to desktop...";

        _activeOpCts?.Cancel();
        _activeOpCts?.Dispose();
        _activeOpCts = new CancellationTokenSource();
        var ct = _activeOpCts.Token;

        try
        {
            await RunSyncCoreAsync(_stateStore.Current.PairedServerUrl!, _stateStore.Current.BearerToken!, ct);
        }
        catch (SyncUnauthorizedException ex)
        {
            ForgetServer();
            ErrorMessage = $"{ex.Message} Pair again with a fresh 6-digit PIN.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not reach desktop PC: {ex.Message}";
            _loggingService.Error("Mobile sync failed.", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunSyncCoreAsync(string baseUrl, string bearerToken, CancellationToken ct)
    {
        var progress = new Progress<SyncProgress>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressText = p.StatusText;
                ProgressFraction = p.Fraction;
            });
        });

        using var source = new LanSyncSource(baseUrl, bearerToken);
        var result = await _syncService.SyncAsync(source, progress, ct);

        _stateStore.Update(s => s.LastSyncedAtUtc = result.CompletedAtUtc);
        await _repository.ReloadAsync();
        RefreshStateSummary();

        StatusBanner = result.ImagesDownloaded > 0 || result.SongsUpdated || result.ImagesDeleted > 0
            ? $"Synced {result.SongCount} songs ({result.ImagesDownloaded} new pages, {result.ImagesDeleted} removed)."
            : $"Already up to date ({result.SongCount} songs).";
    }

    private void ForgetServer()
    {
        _stateStore.Update(state =>
        {
            state.PairedServerUrl = null;
            state.PairedServerName = null;
            state.PairedServerId = null;
            state.BearerToken = null;
        });

        StatusBanner = null;
        RefreshStateSummary();
    }

    private void RefreshStateSummary()
    {
        IsPaired = _stateStore.IsPaired;
        PairedServerName = _stateStore.Current.PairedServerName ?? "Desktop PC";
        PairedServerUrl = _stateStore.Current.PairedServerUrl ?? string.Empty;
        LastSyncedText = _stateStore.Current.LastSyncedAtUtc.HasValue
            ? $"Last synced {_stateStore.Current.LastSyncedAtUtc.Value.ToLocalTime():MMM d, h:mm tt}"
            : "Not synced yet";

        var (imageCount, totalBytes) = _repository.GetLocalCacheStats();
        var mb = totalBytes / (1024.0 * 1024.0);
        CacheStatsText = $"{_repository.CurrentSongs.Count} songs  •  {imageCount} tab pages ({mb:0.0} MB)";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _discoveryCts.Cancel();
            _discoveryListener.Dispose();
            _discoveryCts.Dispose();
            _activeOpCts?.Cancel();
            _activeOpCts?.Dispose();
        }

        base.Dispose(disposing);
    }
}
