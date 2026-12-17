using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Shared.Modals.MobileSync;

public class MobileSyncModalViewModel : ViewModelBase
{
    private readonly IMobileSyncServer _syncServer;
    private readonly ISettingsService _settingsService;
    private readonly IModalService _modalService;
    private readonly bool _wasRunningBeforeModal;
    private bool _isCleanedUp;

    [Reactive] public string StatusMessage { get; private set; } = string.Empty;
    [Reactive] public string? LastError { get; private set; }
    [Reactive] public string AddressSummary { get; private set; } = string.Empty;
    [Reactive] public string? FormattedPin { get; private set; }
    [Reactive] public bool HasActivePin { get; private set; }
    [Reactive] public int PairedDeviceCount { get; private set; }

    public ICommand NewPinCommand { get; }
    public ICommand CloseCommand { get; }

    public MobileSyncModalViewModel(
        IMobileSyncServer syncServer,
        ISettingsService settingsService,
        IModalService modalService)
    {
        _syncServer = syncServer;
        _settingsService = settingsService;
        _modalService = modalService;

        _wasRunningBeforeModal = _syncServer.CurrentState.IsRunning;
        _syncServer.Start(enablePairing: true);

        NewPinCommand = ReactiveCommand.Create(() =>
        {
            _syncServer.StartPairingWindow();
        });

        CloseCommand = ReactiveCommand.Create(() =>
        {
            CleanupOnClose();
            _modalService.CloseModal();
        });

        _syncServer.StateChanged
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(ApplyState)
            .DisposeWith(Disposables);

        _modalService.CloseModalObservable
            .Take(1)
            .Subscribe(_ => CleanupOnClose())
            .DisposeWith(Disposables);
    }

    private void ApplyState(MobileSyncServerState state)
    {
        StatusMessage = state.StatusMessage;
        LastError = state.LastError;
        PairedDeviceCount = _settingsService.Current.PairedMobileDevices.Count;

        AddressSummary = state.LocalIpAddresses.Count > 0
            ? string.Join("  •  ", state.LocalIpAddresses.Select(ip => $"{ip}:{state.ListeningPort}"))
            : $"Port {state.ListeningPort}";

        HasActivePin = !string.IsNullOrEmpty(state.ActivePairingPin);
        FormattedPin = state.ActivePairingPin is { Length: 6 } pin
            ? $"{pin[..3]} {pin[3..]}"
            : state.ActivePairingPin;
    }

    private void CleanupOnClose()
    {
        if (_isCleanedUp)
            return;

        _isCleanedUp = true;
        _syncServer.CancelPairingWindow();

        if (!_wasRunningBeforeModal && !_settingsService.Current.MobileSyncAutoStart)
            _syncServer.Stop();

        Dispose();
    }
}
