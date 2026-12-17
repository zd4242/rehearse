using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.MobileSync;

public class MobileSyncSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly IMobileSyncServer _syncServer;
    private bool _isInitializing = true;

    [Reactive] public bool MobileSyncAutoStart { get; set; }
    [Reactive] public bool IsServerRunning { get; private set; }
    [Reactive] public string StatusMessage { get; private set; } = string.Empty;
    [Reactive] public string? LastError { get; private set; }
    [Reactive] public string ServerAddressText { get; private set; } = string.Empty;
    [Reactive] public string? FormattedPin { get; private set; }
    [Reactive] public bool HasActivePin { get; private set; }
    [Reactive] public bool HasPairedDevices { get; private set; }

    public ObservableCollection<PairedDeviceItemViewModel> PairedDevices { get; } = [];

    public ICommand ToggleServerCommand { get; }
    public ICommand StartPairingCommand { get; }
    public ICommand CancelPairingCommand { get; }

    public MobileSyncSettingsViewModel(
        ISettingsService settingsService,
        IMobileSyncServer syncServer)
    {
        _settingsService = settingsService;
        _syncServer = syncServer;

        MobileSyncAutoStart = settingsService.Current.MobileSyncAutoStart;
        _isInitializing = false;

        this.WhenAnyValue(x => x.MobileSyncAutoStart)
            .Skip(1)
            .Where(_ => !_isInitializing)
            .Subscribe(enabled =>
            {
                _settingsService.Update(s => s.MobileSyncAutoStart = enabled);
                if (enabled)
                    _syncServer.Start(enablePairing: false);
                else
                    _syncServer.Stop();
            })
            .DisposeWith(Disposables);

        ToggleServerCommand = ReactiveCommand.Create(() =>
        {
            if (_syncServer.CurrentState.IsRunning)
                _syncServer.Stop();
            else
                _syncServer.Start(enablePairing: false);
        });

        StartPairingCommand = ReactiveCommand.Create(() =>
        {
            _syncServer.StartPairingWindow();
        });

        CancelPairingCommand = ReactiveCommand.Create(() =>
        {
            _syncServer.CancelPairingWindow();
        });

        _syncServer.StateChanged
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(ApplyServerState)
            .DisposeWith(Disposables);

        _settingsService.SettingsChanged
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => RefreshPairedDevices())
            .DisposeWith(Disposables);

        RefreshPairedDevices();
    }

    private void ApplyServerState(MobileSyncServerState state)
    {
        IsServerRunning = state.IsRunning;
        StatusMessage = state.StatusMessage;
        LastError = state.LastError;

        var ips = state.LocalIpAddresses.Count > 0
            ? string.Join(", ", state.LocalIpAddresses.Select(ip => $"{ip}:{state.ListeningPort}"))
            : $"Port {state.ListeningPort}";

        ServerAddressText = ips;
        HasActivePin = !string.IsNullOrEmpty(state.ActivePairingPin);
        FormattedPin = state.ActivePairingPin is { Length: 6 } pin
            ? $"{pin[..3]} {pin[3..]}"
            : state.ActivePairingPin;

        RefreshPairedDevices();
    }

    private void RefreshPairedDevices()
    {
        PairedDevices.Clear();
        foreach (var device in _settingsService.Current.PairedMobileDevices.OrderByDescending(d => d.PairedAtUtc))
            PairedDevices.Add(new PairedDeviceItemViewModel(device, _syncServer.RevokeDeviceAsync));

        HasPairedDevices = PairedDevices.Count > 0;
    }
}
