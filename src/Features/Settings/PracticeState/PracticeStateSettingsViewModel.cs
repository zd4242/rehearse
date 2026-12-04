using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.PracticeState;

public class PracticeStateSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly ISongStateService _songStateService;
    private readonly IModalService _modalService;
    private readonly INotificationService _notificationService;

    [Reactive] public bool RememberSongState { get; set; }
    [Reactive] public bool RememberVideoPlaybackState { get; set; }
    [Reactive] public bool RememberTablatureState { get; set; }
    [Reactive] public bool RememberLayoutState { get; set; }

    [ObservableAsProperty] public bool HasSavedStates { get; }

    public ReactiveCommand<Unit, Unit> ClearSavedStatesCommand { get; }

    public PracticeStateSettingsViewModel(
        ISettingsService settingsService,
        ISongStateService songStateService,
        IModalService modalService,
        INotificationService notificationService)
    {
        _settingsService = settingsService;
        _songStateService = songStateService;
        _modalService = modalService;
        _notificationService = notificationService;

        var current = settingsService.Current;
        RememberSongState = current.RememberSongState;
        RememberVideoPlaybackState = current.RememberVideoPlaybackState;
        RememberTablatureState = current.RememberTablatureState;
        RememberLayoutState = current.RememberLayoutState;

        this.WhenAnyValue(x => x.RememberSongState)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.RememberSongState = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.RememberVideoPlaybackState)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.RememberVideoPlaybackState = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.RememberTablatureState)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.RememberTablatureState = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.RememberLayoutState)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.RememberLayoutState = v))
            .DisposeWith(Disposables);

        _songStateService.HasSavedStates
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.HasSavedStates)
            .DisposeWith(Disposables);

        var canClear = this.WhenAnyValue(x => x.HasSavedStates);
        ClearSavedStatesCommand = ReactiveCommand.Create(ConfirmClearSavedStates, canClear)
            .DisposeWith(Disposables);
    }

    private void ConfirmClearSavedStates()
    {
        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = "Clear saved playback positions, looping status, tablature pages, and tab layouts for all songs? Your songs and loop sections will not be affected.",
            ConfirmText = "Clear Saved States",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                await _songStateService.ClearAllAsync();
                _notificationService.ShowSuccess("Saved song states cleared.");
            })
        };

        _modalService.ShowModal(confirmationVm);
    }
}
