using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Features.Shared.Modals.LinkMedia;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;

namespace Rehearse.Features.Shared.MediaControls;

public enum AutoGenerateMode
{
    FromStart,
    FromPlayhead,
    TileFromSelected
}

public delegate MediaControlsViewModel MediaControlsFactory(
    IMediaPlayerAdapter player,
    LoopingManager loopingManager,
    Func<Task> onSaveRequired);

public class MediaControlsViewModel : ViewModelBase
{
    private readonly IMediaPlayerAdapter _player;
    private readonly IAudioPlaybackService _audioPlaybackService;
    private readonly IModalService _modalService;
    private readonly INotificationService _notificationService;
    private readonly IMediaLinkService _mediaLinkService;
    private readonly ISettingsService _settingsService;

    private readonly Func<Task> _saveSong; // Injected from the parent so that it can save changes
    private double _previousVolume = PlaybackDefaults.Volume; // Default restore point
    private readonly LoopBoundaryAudioPreviewController _audioPreviewController;
    private readonly LoopHistoryStack _historyStack = new();
    public LoopingManager LoopingManager { get; }

    [Reactive] public Song? Song { get; set; }
    [Reactive] public VideoMediaBase? VideoMedia { get; set; }
    [ObservableAsProperty] public bool IsLinked { get; }
    [ObservableAsProperty] public bool CanManageLink { get; }
    [ObservableAsProperty] public string? LinkButtonTooltip { get; }
    [ObservableAsProperty] public bool IsLocked { get; }
    [ObservableAsProperty] public string? LockButtonTooltip { get; }
    [ObservableAsProperty] public bool IsRippleModeEnabled { get; }
    [ObservableAsProperty] public string? RippleButtonTooltip { get; }
    [ObservableAsProperty] public bool CanMergeSelectedSections { get; }
    [Reactive] public bool CanUndo { get; private set; }
    [Reactive] public bool CanRedo { get; private set; }
    [Reactive] public bool ShowTimelineSectionLabels { get; private set; }
    [Reactive] public bool AlwaysShowTimelineGroupLabels { get; private set; }
    [Reactive] public double AutoGenerateLengthSeconds { get; set; } = 8.0;
    [Reactive] public bool AutoGenerateReplaceExisting { get; set; } = true;
    [Reactive] public double InsertGapSeconds { get; set; } = 2.0;

    // --- State observed from the Adapter ---
    [ObservableAsProperty] public TimeSpan CurrentTime { get; }
    [ObservableAsProperty] public TimeSpan Duration { get; }
    [ObservableAsProperty] public bool IsPlaying { get; }
    [ObservableAsProperty] public double PlaybackRate { get; }
    [Reactive] public double Volume { get; set; } = PlaybackDefaults.Volume;
    [Reactive] public double SliderPosition { get; set; }
    [ObservableAsProperty] public bool IsMuted { get; }
    [ObservableAsProperty] public string? StatusText { get; }
    [ObservableAsProperty] public bool IsStatusNoticeVisible { get; }
    [ObservableAsProperty] public bool AreControlsEnabled { get; }
    public bool SupportsFinePlaybackRate => _player.SupportsFinePlaybackRate;
    public double MaxVolume => _player.MaxVolume;
    public double MaxPlaybackRate => _player.MaxPlaybackRate;
    public string SpeedControlTooltip => SupportsFinePlaybackRate
        ? "Playback Speed — drag horizontally to adjust (Shift for fine), double-click to reset to 1.00x, or scroll"
        : "Playback Speed — drag horizontally to adjust, double-click to reset to 1.00x, or scroll";

    // --- Intro tick signals (bound to VideoTimelineControl for glow animation) ---
    [Reactive] public int TickFiredCount { get; private set; }
    [Reactive] public bool IsLastTickFired { get; private set; }

    [Reactive] public bool IsAudioPreviewEnabled { get; set; }
    [Reactive] public VideoStoryboard? CurrentStoryboard { get; private set; }
    [Reactive] public AudioWaveform? CurrentWaveform { get; private set; }

    // --- Commands ---
    public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipBackwardCommand { get; }
    public ReactiveCommand<Unit, Unit> IncreasePlaybackRateCommand { get; }
    public ReactiveCommand<Unit, Unit> DecreasePlaybackRateCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleMuteCommand { get; }
    public ReactiveCommand<Unit, Unit> IncreaseVolumeCommand { get; }
    public ReactiveCommand<Unit, Unit> DecreaseVolumeCommand { get; }

    // Looping Commands
    public ReactiveCommand<Unit, Unit> ToggleLoopingCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleLoopSectionsPanelCommand { get; }
    public ReactiveCommand<Unit, Unit> SetLoopStartCommand { get; }
    public ReactiveCommand<Unit, Unit> SetLoopEndCommand { get; }
    public ReactiveCommand<Unit, Unit> RestartLoopCommand { get; }
    public ReactiveCommand<Unit, Unit> AddNewLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> BeginRenameLoopSectionCommand { get; }
    public ReactiveCommand<Unit, Unit> RenameSelectedLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> CommitRenameLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> CancelRenameLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> ResetSectionToAutoNameCommand { get; }
    public ReactiveCommand<LoopSection, Unit> DeleteLoopSectionCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteSelectedSectionsCommand { get; }
    public ReactiveCommand<LoopSection, Unit> DeleteSectionsFromHereToEndCommand { get; }
    public ReactiveCommand<Unit, Unit> ManageLinkCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleLockCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleRippleModeCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleAudioPreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> UndoLoopEditCommand { get; }
    public ReactiveCommand<Unit, Unit> RedoLoopEditCommand { get; }
    public ReactiveCommand<Unit, Unit> TestLoopSeamCommand { get; }
    public ReactiveCommand<Unit, Unit> SplitOrPunchAtPlayheadCommand { get; }
    public ReactiveCommand<Unit, Unit> MergeSelectedSectionsCommand { get; }
    public ReactiveCommand<double, Unit> NudgeLoopStartCommand { get; }
    public ReactiveCommand<double, Unit> NudgeLoopEndCommand { get; }

    /// <summary>
    /// A bare signal the timeline acts on; the viewport lives in the control, so there is nothing
    /// for the view model to carry here.
    /// </summary>
    public ReactiveCommand<Unit, Unit> ZoomToSelectedLoopCommand { get; }

    // Group Commands
    public ReactiveCommand<Unit, Unit> AddNewGroupCommand { get; }
    public ReactiveCommand<Unit, Unit> GroupSelectedSectionsCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> UngroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> DeleteGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> DeleteGroupAndSectionsCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> BeginRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> CommitRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> CancelRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> AutoNameGroupSectionsCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> ToggleGroupCollapsedCommand { get; }
    public ReactiveCommand<LoopSection, Unit> RemoveSectionFromGroupCommand { get; }

    private static readonly TimeSpan _loopStartSeekTolerance = TimeSpan.FromMilliseconds(250);
    private const double _defaultNudgeStepSec = 0.05;
    private const double _fineNudgeStepSec = 0.01;

    // Volume points per keypress. On a square-law slider this is a fine ~2.5 points of slider
    // travel near full volume and a coarser jump down in the quiet end where the curve is steep.
    private const double _volumeHotkeyStep = 5.0;

    private CancellationTokenSource? _loopRestartCts;
    private bool IsLoopRestartInProgress => _loopRestartCts != null;
    private bool _isProgrammaticSelectionChange;
    private bool _syncingVolume;
    private LoopSection? _selectionAnchorSection;

    // Active drag gesture state (boundary trim or body slide) for live ripple preview + single Undo entry
    private LoopItemsSnapshot? _dragUndoSnapshot;
    private List<SectionTimeSnapshot>? _dragTimeSnapshot;
    private LoopSection? _dragActiveSection;
    private BoundaryEdge? _dragActiveEdge;
    private IReadOnlyList<LoopSection> _dragPendingOverflow = [];
    private bool _dragModifiedAnySection;

    public Action<Action>? AutoTrackSelectionWrapper { get; set; }
    public bool SuppressAutoTrackSelection { get; set; }

    private static bool IsNonRoutineStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return false;

        return !status.Equals("Playing", StringComparison.OrdinalIgnoreCase)
            && !status.Equals("Paused", StringComparison.OrdinalIgnoreCase)
            && !status.Equals("Ready", StringComparison.OrdinalIgnoreCase)
            && !status.Equals("Stopped", StringComparison.OrdinalIgnoreCase)
            && !status.Equals("Unstarted", StringComparison.OrdinalIgnoreCase)
            && !status.Equals("Ended", StringComparison.OrdinalIgnoreCase);
    }

    private double VolumeToSlider(double vol)
    {
        if (!_player.UsesLinearVolumeSlider)
            return Math.Pow(Math.Max(vol, 0) / 100.0, 0.5) * 100.0;

        var maxVol = _player.MaxVolume;
        var clamped = Math.Clamp(vol, 0, maxVol);
        if (maxVol <= PlaybackDefaults.NominalMaxVolume)
            return clamped;

        var nominalPos = PlaybackDefaults.NominalVolumeSliderPosition;
        if (clamped <= PlaybackDefaults.NominalMaxVolume)
            return clamped / PlaybackDefaults.NominalMaxVolume * nominalPos;

        return nominalPos + (clamped - PlaybackDefaults.NominalMaxVolume) / (maxVol - PlaybackDefaults.NominalMaxVolume) * (100.0 - nominalPos);
    }

    private double SliderToVolume(double pos)
    {
        if (!_player.UsesLinearVolumeSlider)
        {
            var vol = Math.Pow(Math.Max(pos, 0) / 100.0, 2.0) * 100.0;
            return vol < 1.0 ? 0.0 : vol;  // Sub-1% volumes behave as 0 in the YT player, so snap cleanly
        }

        var maxVol = _player.MaxVolume;
        var clamped = Math.Clamp(pos, 0, 100.0);
        if (maxVol <= PlaybackDefaults.NominalMaxVolume)
            return clamped;

        var nominalPos = PlaybackDefaults.NominalVolumeSliderPosition;
        if (clamped <= nominalPos)
            return clamped / nominalPos * PlaybackDefaults.NominalMaxVolume;

        return PlaybackDefaults.NominalMaxVolume + (clamped - nominalPos) / (100.0 - nominalPos) * (maxVol - PlaybackDefaults.NominalMaxVolume);
    }

    public MediaControlsViewModel(
        IMediaPlayerAdapter player,
        LoopingManager loopingManager,
        IAudioPlaybackService audioPlaybackService,
        IModalService modalService,
        INotificationService notificationService,
        IHotkeyService hotkeyService,
        IMediaLinkService mediaLinkService,
        ISettingsService settingsService,
        Func<Task> onSaveRequired)
    {
        _player = player;
        LoopingManager = loopingManager;
        _audioPlaybackService = audioPlaybackService;
        _modalService = modalService;
        _notificationService = notificationService;
        _mediaLinkService = mediaLinkService;
        _settingsService = settingsService;
        _saveSong = onSaveRequired;
        _audioPreviewController = new LoopBoundaryAudioPreviewController(player, loopingManager, settingsService);
        Disposables.Add(_audioPreviewController);

        IsAudioPreviewEnabled = settingsService.Current.EnableBoundaryAvFeedback;
        ShowTimelineSectionLabels = settingsService.Current.ShowTimelineSectionLabels;
        AlwaysShowTimelineGroupLabels = settingsService.Current.AlwaysShowTimelineGroupLabels;
        AutoGenerateLengthSeconds = Math.Clamp(settingsService.Current.LastAutoGenerateLengthSeconds, 0.5, 600.0);

        this.WhenAnyValue(x => x.IsAudioPreviewEnabled)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(enabled => _settingsService.Update(s => s.EnableBoundaryAvFeedback = enabled))
            .DisposeWith(Disposables);

        settingsService.SettingsChanged
            .Select(s => s.ShowTimelineSectionLabels)
            .DistinctUntilChanged()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(show => ShowTimelineSectionLabels = show)
            .DisposeWith(Disposables);

        settingsService.SettingsChanged
            .Select(s => s.AlwaysShowTimelineGroupLabels)
            .DistinctUntilChanged()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(show => AlwaysShowTimelineGroupLabels = show)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.VideoMedia)
            .Select(m => m != null
                ? m.WhenAnyValue(x => x.LinkedMediaId).Select(id => id.HasValue)
                : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.IsLinked)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsLinked)
            .Select(linked => linked ? "Manage Link" : "Link Loop Sections")
            .ToPropertyEx(this, x => x.LinkButtonTooltip)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.VideoMedia)
            .Select(m => m != null
                ? m.WhenAnyValue(x => x.IsLocked)
                : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.IsLocked)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsLocked)
            .Select(locked => locked ? "Unlock Loop Sections" : "Lock Loop Sections")
            .ToPropertyEx(this, x => x.LockButtonTooltip)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.VideoMedia)
            .Select(m => m != null
                ? m.WhenAnyValue(x => x.IsRippleModeEnabled)
                : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.IsRippleModeEnabled)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsRippleModeEnabled)
            .Select(ripple => ripple
                ? "Ripple / Chain Mode ON — boundary edits shift subsequent/ancestor sections (hold Alt for single edit, Ctrl for rolling seam)"
                : "Ripple / Chain Mode OFF — click to shift subsequent/ancestor sections when adjusting boundaries")
            .ToPropertyEx(this, x => x.RippleButtonTooltip)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.LoopingManager.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null)
                    return Observable.Return(false);

                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default)
                    .Select(_ => sections.Count >= 2);
            })
            .Switch()
            .ToPropertyEx(this, x => x.CanMergeSelectedSections)
            .DisposeWith(Disposables);

        // Show the link button only when already linked (unlink still needed) OR there is more
        // than one video in the song to link with. Re-evaluates when Song or its Media changes.
        this.WhenAnyValue(x => x.Song, x => x.IsLinked)
            .Select(t =>
            {
                var (song, isLinked) = t;
                if (isLinked)
                    return Observable.Return(true);
                if (song == null)
                    return Observable.Return(false);

                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => song.Media.CollectionChanged += h,
                        h => song.Media.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default)
                    .Select(_ => song.Media.OfType<VideoMediaBase>().Count() > 1);
            })
            .Switch()
            .ToPropertyEx(this, x => x.CanManageLink)
            .DisposeWith(Disposables);

        // Bind Adapter Inputs to Properties
        _player.CurrentTime
            .ToPropertyEx(this, x => x.CurrentTime)
            .DisposeWith(Disposables);

        _player.Duration
            .ToPropertyEx(this, x => x.Duration)
            .DisposeWith(Disposables);

        _player.IsPlaying
            .ToPropertyEx(this, x => x.IsPlaying)
            .DisposeWith(Disposables);

        _player.PlaybackRate
            .ToPropertyEx(this, x => x.PlaybackRate)
            .DisposeWith(Disposables);

        SliderPosition = VolumeToSlider(Volume);

        _player.Volume
            .DistinctUntilChanged()
            .Subscribe(vol => Volume = vol)
            .DisposeWith(Disposables);

        // Volume → SliderPosition: sync slider display whenever volume changes from any source.
        // _syncingVolume blocks re-entry so SliderPosition → Volume → SliderPosition doesn't loop.
        // This works because ReactiveUI fires subscriptions synchronously, so the flag is still true
        // when the inner WhenAnyValue(SliderPosition) fires.
        this.WhenAnyValue(x => x.Volume)
            .Subscribe(vol =>
            {
                if (_syncingVolume) return;
                _syncingVolume = true;
                SliderPosition = VolumeToSlider(vol);
                _syncingVolume = false;
            })
            .DisposeWith(Disposables);

        // SliderPosition → Volume: user dragged the slider.
        this.WhenAnyValue(x => x.SliderPosition)
            .Skip(1)
            .Subscribe(pos =>
            {
                if (_syncingVolume) return;
                Volume = SliderToVolume(pos);
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Volume)
            .Skip(1) // Skip initial binding
            .DistinctUntilChanged()
            .Throttle(TimeSpan.FromMilliseconds(40)) // Prevent flooding commands while dragging
            .Subscribe(vol => _player.SetVolume(vol))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Volume)
            .Select(vol => vol <= 0)
            .ToPropertyEx(this, x => x.IsMuted)
            .DisposeWith(Disposables);

        _player.PlaybackStatusText
            .ToPropertyEx(this, x => x.StatusText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.StatusText)
            .Select(IsNonRoutineStatus)
            .ToPropertyEx(this, x => x.IsStatusNoticeVisible)
            .DisposeWith(Disposables);

        _player.CanControlPlayer
            .ToPropertyEx(this, x => x.AreControlsEnabled)
            .DisposeWith(Disposables);

        // Setup Playback Commands
        PlayPauseCommand = ReactiveCommand.Create(() =>
        {
            _audioPreviewController.EndAudioPreviewIfActive();

            // A press during a count-in is spent cancelling it, leaving the player where it sits
            if (CancelLoopRestart())
                return;

            if (IsPlaying)
                _player.Pause();
            else
                _player.Play();
        });

        SkipForwardCommand = ReactiveCommand.Create(() =>
        {
            _audioPreviewController.EndAudioPreviewIfActive();
            _player.SeekTo(CurrentTime + TimeSpan.FromSeconds(5));
        });
        SkipBackwardCommand = ReactiveCommand.Create(() =>
        {
            _audioPreviewController.EndAudioPreviewIfActive();
            _player.SeekTo(CurrentTime - TimeSpan.FromSeconds(5));
        });
        IncreasePlaybackRateCommand = ReactiveCommand.Create(() => AdjustPlaybackRate(0.1));
        DecreasePlaybackRateCommand = ReactiveCommand.Create(() => AdjustPlaybackRate(-0.1));
        ToggleMuteCommand = ReactiveCommand.Create(ToggleMute);
        IncreaseVolumeCommand = ReactiveCommand.Create(() => AdjustVolume(_volumeHotkeyStep));
        DecreaseVolumeCommand = ReactiveCommand.Create(() => AdjustVolume(-_volumeHotkeyStep));

        // Setup Looping Commands
        var singleSectionSelected = this.WhenAnyValue(
             x => x.LoopingManager.SingleActiveLoopSection)
             .ObserveOn(RxApp.MainThreadScheduler);

        ToggleLoopingCommand = ReactiveCommand.Create(() =>
        {
            LoopingManager.LoopingActive = !LoopingManager.LoopingActive;
        });
        ToggleLoopSectionsPanelCommand = ReactiveCommand.Create(() => { });
        SetLoopStartCommand = ReactiveCommand.CreateFromTask(SetLoopStartAsync, singleSectionSelected);
        SetLoopEndCommand = ReactiveCommand.CreateFromTask(SetLoopEndAsync, singleSectionSelected);
        RestartLoopCommand = ReactiveCommand.CreateFromTask(RestartLoopAsync);
        AddNewLoopSectionCommand = ReactiveCommand.CreateFromTask(AddNewLoopSectionAsync);
        BeginRenameLoopSectionCommand = ReactiveCommand.Create<LoopSection>(BeginRenameLoopSection);
        RenameSelectedLoopSectionCommand = ReactiveCommand.CreateFromTask(
            BeginRenameSelectedLoopSectionAsync, singleSectionSelected);
        CommitRenameLoopSectionCommand = ReactiveCommand.CreateFromTask<LoopSection>(CommitRenameAsync);
        CancelRenameLoopSectionCommand = ReactiveCommand.Create<LoopSection>(CancelRename);
        ResetSectionToAutoNameCommand = ReactiveCommand.CreateFromTask<LoopSection>(ResetSectionToAutoNameAsync);
        DeleteLoopSectionCommand = ReactiveCommand.CreateFromTask<LoopSection>(DeleteLoopSectionAsync);
        DeleteSelectedSectionsCommand = ReactiveCommand.CreateFromTask(DeleteSelectedSectionsAsync);
        DeleteSectionsFromHereToEndCommand = ReactiveCommand.CreateFromTask<LoopSection>(DeleteSectionsFromHereToEndAsync);
        // Deliberately ungated: HotkeyService marks the key handled before testing CanExecute, so a
        // gate here would swallow the keystroke instead of letting it fall through.
        ZoomToSelectedLoopCommand = ReactiveCommand.Create(() => { });
        ManageLinkCommand = ReactiveCommand.Create(OpenLinkModal);
        ToggleLockCommand = ReactiveCommand.CreateFromTask(ToggleLockAsync);
        ToggleRippleModeCommand = ReactiveCommand.CreateFromTask(ToggleRippleModeAsync);
        ToggleAudioPreviewCommand = ReactiveCommand.Create(() => { IsAudioPreviewEnabled = !IsAudioPreviewEnabled; });
        UndoLoopEditCommand = ReactiveCommand.CreateFromTask(UndoLoopEditAsync);
        RedoLoopEditCommand = ReactiveCommand.CreateFromTask(RedoLoopEditAsync);
        TestLoopSeamCommand = ReactiveCommand.Create(TestLoopSeam, singleSectionSelected);
        SplitOrPunchAtPlayheadCommand = ReactiveCommand.CreateFromTask(SplitOrPunchAtPlayheadAsync);
        MergeSelectedSectionsCommand = ReactiveCommand.CreateFromTask(MergeSelectedSectionsAsync);
        NudgeLoopStartCommand = ReactiveCommand.CreateFromTask<double>(delta => AdjustActiveLoopStartTime(delta, save: true));
        NudgeLoopEndCommand = ReactiveCommand.CreateFromTask<double>(delta => AdjustActiveLoopEndTime(delta, save: true));

        AddNewGroupCommand = ReactiveCommand.CreateFromTask(AddNewGroupAsync);
        GroupSelectedSectionsCommand = ReactiveCommand.CreateFromTask(GroupSelectedSectionsAsync);
        UngroupCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(UngroupAsync);
        DeleteGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(TryDeleteGroup);
        DeleteGroupAndSectionsCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(g => DeleteGroupAsync(g, deleteSections: true));
        BeginRenameGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(BeginRenameGroup);
        CommitRenameGroupCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(CommitRenameGroupAsync);
        CancelRenameGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(CancelRenameGroup);
        AutoNameGroupSectionsCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(AutoNameGroupSectionsAsync);
        ToggleGroupCollapsedCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(ToggleGroupCollapsedAsync);
        RemoveSectionFromGroupCommand = ReactiveCommand.CreateFromTask<LoopSection>(RemoveSectionFromGroupAsync);

        // Looping time check - restart loop if looping active
        // Suppressed while a boundary audio preview is active — the preview controller drives
        // its own short-window loop and restores playback when the user settles. An inverted
        // selection would read as "outside the loop" on every tick, so it never triggers a restart.
        this.WhenAnyValue(x => x.CurrentTime)
            .Where(_ => LoopingManager.LoopingActive
                        && LoopingManager.LoopSectionTimesValid
                        && !IsLoopRestartInProgress
                        && !LoopingManager.IsAudioPreviewingBoundary)
            .Where(IsOutsideLoop)
            .Select(_ => Unit.Default)
            .InvokeCommand(RestartLoopCommand)
            .DisposeWith(Disposables);

        // Looping time check - Make selected loop section UI track the video's time (when looping not active)
        this.WhenAnyValue(x => x.CurrentTime)
            .Where(_ => !SuppressAutoTrackSelection
                        && !LoopingManager.LoopingActive
                        && !LoopingManager.MultiLoopSectionModeActive
                        && LoopingManager.SelectedLoopSections.Count <= 1
                        && !LoopingManager.IsAudioPreviewingBoundary)
            .Where(time => LoopingManager.SelectedLoopSections.Count == 0
                           || (LoopingManager.LoopingEndTime != null && IsOutsideLoop(time)))
            .Throttle(TimeSpan.FromMilliseconds(50), RxApp.MainThreadScheduler)
            .Subscribe(time =>
            {
                var sections = LoopingManager.AllLoopSections;
                if (sections.Count == 0)
                    return;

                foreach (var candidate in sections)
                {
                    if (time >= candidate.StartTime && time <= candidate.EndTime)
                    {
                        if (AutoTrackSelectionWrapper != null)
                            AutoTrackSelectionWrapper(() => SetSelectedLoopSection(candidate));
                        else
                            SetSelectedLoopSection(candidate);
                        return;
                    }
                }

                // No section covers the current time — clear selection
                if (LoopingManager.SelectedLoopSections.Count > 0)
                {
                    _isProgrammaticSelectionChange = true;
                    try
                    {
                        LoopingManager.SelectedLoopSections.Clear();
                    }
                    finally
                    {
                        _isProgrammaticSelectionChange = false;
                    }
                }
            })
            .DisposeWith(Disposables);

        // Seek to the start time of a newly selected loop section (user-initiated)
        this.WhenAnyValue(x => x.LoopingManager.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null)
                    return Observable.Return<IReadOnlyList<LoopSection>>(Array.Empty<LoopSection>());

                var collectionChanges = Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => sections.ToList() as IReadOnlyList<LoopSection>);

                return collectionChanges.StartWith(sections.ToList());
            })
            .Switch()
            .Where(_ => !_isProgrammaticSelectionChange)
            .Where(sections => sections.Count == 1)
            .Subscribe(sections => SeekToLoopSection(sections[0]))
            .DisposeWith(Disposables);

        SetUpHotkeys(hotkeyService);

        Disposables.Add(Disposable.Create(() =>
        {
            CurrentStoryboard?.Dispose();
            CurrentStoryboard = null;
        }));
    }

    public void SetStoryboard(VideoStoryboard? storyboard)
    {
        if (ReferenceEquals(CurrentStoryboard, storyboard))
            return;

        var previous = CurrentStoryboard;
        CurrentStoryboard = storyboard;
        previous?.Dispose();
    }

    public void SetWaveform(AudioWaveform? waveform)
    {
        if (ReferenceEquals(CurrentWaveform, waveform))
            return;

        CurrentWaveform = waveform;
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        // The player these controls drive is the song tab's view model, which is what
        // SongDetailViewModel publishes as the active scope — so it doubles as the scope token.
        var scope = _player;

        this.WhenActivated(d =>
        {
            // 'R' -> restart loop
            hotkeyService.RegisterKey(
                new KeyGesture(Key.R),
                RestartLoopCommand,
                scope
            ).DisposeWith(d);

            // '<' -> slow down playback rate
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemComma, KeyModifiers.Shift),
                DecreasePlaybackRateCommand,
                scope
            ).DisposeWith(d);

            // '>' -> speed up playback rate
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemPeriod, KeyModifiers.Shift),
                IncreasePlaybackRateCommand,
                scope
            ).DisposeWith(d);

            // 'J' or left arrow -> skip backwards
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.J), new KeyGesture(Key.Left)],
                SkipBackwardCommand,
                scope
            ).DisposeWith(d);

            // space or 'K' -> play/pause
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Space), new KeyGesture(Key.K)],
                PlayPauseCommand,
                scope
            ).DisposeWith(d);

            // 'L' or right arrow -> skip forward
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.L), new KeyGesture(Key.Right)],
                SkipForwardCommand,
                scope
            ).DisposeWith(d);

            // up arrow -> raise volume
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Up),
                IncreaseVolumeCommand,
                scope
            ).DisposeWith(d);

            // down arrow -> lower volume
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Down),
                DecreaseVolumeCommand,
                scope
            ).DisposeWith(d);

            // 'M' -> toggle mute
            hotkeyService.RegisterKey(
                new KeyGesture(Key.M),
                ToggleMuteCommand,
                scope
            ).DisposeWith(d);

            // 'F2' -> rename the selected loop section
            hotkeyService.RegisterKey(
                new KeyGesture(Key.F2),
                RenameSelectedLoopSectionCommand,
                scope
            ).DisposeWith(d);

            // 'Z' -> frame the selected loop on the timeline, or back out to the whole video
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Z),
                ZoomToSelectedLoopCommand,
                scope
            ).DisposeWith(d);

            // '[' -> set selected loop start to current time
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemOpenBrackets),
                SetLoopStartCommand,
                scope
            ).DisposeWith(d);

            // ']' -> set selected loop end to current time
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemCloseBrackets),
                SetLoopEndCommand,
                scope
            ).DisposeWith(d);

            // Alt+Left / Alt+Right (+ Shift for fine) -> nudge loop start boundary
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Left, KeyModifiers.Alt),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopStartTime(-_defaultNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Right, KeyModifiers.Alt),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopStartTime(_defaultNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Left, KeyModifiers.Alt | KeyModifiers.Shift),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopStartTime(-_fineNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Right, KeyModifiers.Alt | KeyModifiers.Shift),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopStartTime(_fineNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);

            // Ctrl+Left / Ctrl+Right (+ Shift for fine) -> nudge loop end boundary
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Left, KeyModifiers.Control),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopEndTime(-_defaultNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Right, KeyModifiers.Control),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopEndTime(_defaultNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Left, KeyModifiers.Control | KeyModifiers.Shift),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopEndTime(-_fineNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Right, KeyModifiers.Control | KeyModifiers.Shift),
                ReactiveCommand.CreateFromTask(() => AdjustActiveLoopEndTime(_fineNudgeStepSec, save: true)),
                scope
            ).DisposeWith(d);

            // 'S' -> split or punch loop section at playhead
            hotkeyService.RegisterKey(
                new KeyGesture(Key.S),
                SplitOrPunchAtPlayheadCommand,
                scope
            ).DisposeWith(d);

            // 'T' -> test loop seam turnaround
            hotkeyService.RegisterKey(
                new KeyGesture(Key.T),
                TestLoopSeamCommand,
                scope
            ).DisposeWith(d);

            // Ctrl+G -> group selected sections & focus inline rename
            hotkeyService.RegisterKey(
                new KeyGesture(Key.G, KeyModifiers.Control),
                GroupSelectedSectionsCommand,
                scope
            ).DisposeWith(d);

            // Delete -> instant delete selected section(s) (Undoable with Ctrl+Z)
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Delete),
                DeleteSelectedSectionsCommand,
                scope
            ).DisposeWith(d);

            // Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z -> Undo / Redo loop edits
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Z, KeyModifiers.Control),
                UndoLoopEditCommand,
                scope
            ).DisposeWith(d);
            hotkeyService.RegisterKeys(
                [
                    new KeyGesture(Key.Y, KeyModifiers.Control),
                    new KeyGesture(Key.Z, KeyModifiers.Control | KeyModifiers.Shift)
                ],
                RedoLoopEditCommand,
                scope
            ).DisposeWith(d);
        });
    }

    private Task SetLoopStartAsync() => SetActiveLoopBoundaryToCurrentTimeAsync(BoundaryEdge.Start);

    private Task SetLoopEndAsync() => SetActiveLoopBoundaryToCurrentTimeAsync(BoundaryEdge.End);

    /// <summary>
    /// Moves one boundary of the selected section to the playhead. If that would cross the other
    /// boundary, the other one follows at the section's previous length so the loop stays playable.
    /// </summary>
    private async Task SetActiveLoopBoundaryToCurrentTimeAsync(BoundaryEdge edge)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        var time = CurrentTime;
        RecordUndoSnapshot();

        if (IsRippleModeEnabled && Duration > TimeSpan.Zero && section.StartTime.HasValue && section.EndTime.HasValue)
        {
            var snap = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
            var result = edge == BoundaryEdge.Start
                ? LoopSectionEditEngine.ComputeRippleStart(snap, section, time, Duration, LoopSection.MinDuration)
                : LoopSectionEditEngine.ComputeRippleEnd(snap, section, time, Duration, LoopSection.MinDuration);
            LoopSectionEditEngine.ApplyResultTimes(result);
            RemoveOverflowSections(result.OverflowSections);
            TryRequestActiveBoundaryAudioPreview(edge);
            await SaveChangesAsync();
            return;
        }

        var length = section is { StartTime: { } oldStart, EndTime: { } oldEnd } && oldEnd - oldStart > LoopSection.MinDuration
            ? oldEnd - oldStart
            : LoopSection.MinDuration;

        if (edge == BoundaryEdge.Start)
        {
            section.StartTime = time;
            if (section.EndTime is not { } end || end - time < LoopSection.MinDuration)
                section.EndTime = time + length;
        }
        else
        {
            section.EndTime = time;
            if (section.StartTime is not { } start || time - start < LoopSection.MinDuration)
                section.StartTime = time - length > TimeSpan.Zero ? time - length : TimeSpan.Zero;
        }

        TryRequestActiveBoundaryAudioPreview(edge);
        await SaveChangesAsync();
    }

    /// <summary>
    /// Every edit here is already applied in memory, so a failed save is reported rather than
    /// rethrown; the next successful save writes the whole song again.
    /// </summary>
    private async Task SaveChangesAsync()
    {
        try
        {
            await _saveSong();
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to save your loop section changes.", ex);
        }
    }

    /// <summary>
    /// Whether the playhead has left the selected loop. A seek lands on the nearest frame, which
    /// can report back fractionally short of the requested time, so a position just before the
    /// loop start is the restart's own seek settling rather than the user leaving the loop.
    /// </summary>
    private bool IsOutsideLoop(TimeSpan time) =>
        time > LoopingManager.LoopingEndTime
        || time < LoopingManager.LoopingStartTime - _loopStartSeekTolerance;

    public void SeekToLoopSection(LoopSection section)
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        if (section.StartTime.HasValue)
            _player.SeekTo(section.StartTime.Value);
    }

    public void SelectAndSeekToLoopSection(LoopSection section)
    {
        SetSelectedLoopSection(section, isProgrammatic: false);
        SeekToLoopSection(section);
    }

    private async Task RestartLoopAsync()
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        if (IsLoopRestartInProgress || LoopingManager.SelectedLoopSections.Count == 0)
            return;

        var startTime = LoopingManager.SelectedLoopSections.Min(x => x.StartTime);
        if (startTime == null)
            return;

        var cts = new CancellationTokenSource();
        _loopRestartCts = cts;
        var token = cts.Token;

        try
        {
            _player.SeekTo(startTime.Value);

            if (LoopingManager.PlayLoopIntroTicks && LoopingManager.NumLoopIntroTicks > 0)
            {
                _player.Pause();
                await _audioPlaybackService.PlayMetronomeTicksAsync(
                    LoopingManager.NumLoopIntroTicks, 700,
                    onTickFired: (i, total) =>
                    {
                        IsLastTickFired = i == total - 1;
                        TickFiredCount++;
                    },
                    cancellationToken: token);

                // Cancellation can land while the final delay's continuation is queued
                token.ThrowIfCancellationRequested();

                // Downbeat flash — fires exactly when video resumes
                IsLastTickFired = true;
                TickFiredCount++;
                _player.Play();
            }
        }
        catch (OperationCanceledException)
        {
            // The user took over playback mid count-in; leave the player as they left it
        }
        finally
        {
            if (_loopRestartCts == cts)
                _loopRestartCts = null;
            cts.Dispose();
        }
    }

    /// <summary>
    /// Aborts an in-progress loop restart, dropping its remaining intro ticks and the resume
    /// that would follow them. Safe to call at any time.
    /// </summary>
    /// <returns>True if a restart was in progress, so the caller can treat it as handled.</returns>
    private bool CancelLoopRestart()
    {
        var cts = _loopRestartCts;
        if (cts == null)
            return false;

        _loopRestartCts = null;
        cts.Cancel();
        return true;
    }

    private async Task AddNewLoopSectionAsync()
    {
        if (IsLocked)
            return;

        RecordUndoSnapshot();
        var defaultLen = TimeSpan.FromSeconds(Math.Clamp(AutoGenerateLengthSeconds, LoopSection.MinDuration.TotalSeconds, 30.0));
        var start = CurrentTime;
        var end = start + defaultLen;
        if (Duration > TimeSpan.Zero && end > Duration)
            end = Duration;

        if (end - start < LoopSection.MinDuration)
            end = start + LoopSection.MinDuration;

        var newSection = new LoopSection
        {
            IsAutoNamed = true,
            StartTime = start,
            EndTime = end
        };

        LoopingManager.Items.Add(newSection);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        SetSelectedLoopSection(newSection);
        _selectionAnchorSection = newSection;
        await SaveChangesAsync();
    }

    private void BeginRenameLoopSection(LoopSection section)
    {
        section.EditingName = section.Name;
        section.IsRenaming = true;
    }

    private async Task BeginRenameSelectedLoopSectionAsync()
    {
        if (LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];

        // The inline editor lives in the section's row, which isn't rendered while its group
        // is collapsed — expand first so the TextBox exists and can take focus.
        if (section.Group is { IsCollapsed: true } group)
            await ToggleGroupCollapsedAsync(group);

        BeginRenameLoopSection(section);
    }

    public async Task CommitRenameAsync(LoopSection section)
    {
        var newName = section.EditingName?.Trim();
        section.IsRenaming = false;

        if (string.IsNullOrWhiteSpace(newName) || newName == section.Name)
            return;

        RecordUndoSnapshot();
        section.IsAutoNamed = false;
        section.Name = newName;
        await SaveChangesAsync();
    }

    private async Task ResetSectionToAutoNameAsync(LoopSection section)
    {
        if (IsLocked || section.IsAutoNamed)
            return;

        RecordUndoSnapshot();
        section.IsAutoNamed = true;
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    public void CancelRename(LoopSection section)
    {
        section.IsRenaming = false;
        section.EditingName = section.Name;
    }

    private async Task DeleteLoopSectionAsync(LoopSection section)
    {
        if (IsLocked)
            return;

        RecordUndoSnapshot();
        RemoveSectionFromCurrentParent(section);
        LoopingManager.SelectedLoopSections.Remove(section);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    private async Task DeleteSelectedSectionsAsync()
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count == 0)
            return;

        var toDelete = LoopingManager.SelectedLoopSections.ToList();
        RecordUndoSnapshot();

        foreach (var section in toDelete)
        {
            RemoveSectionFromCurrentParent(section);
            LoopingManager.SelectedLoopSections.Remove(section);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    private async Task DeleteSectionsFromHereToEndAsync(LoopSection pivotSection)
    {
        if (IsLocked)
            return;

        var ordered = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
        var idx = ordered.FindIndex(x => ReferenceEquals(x.Section, pivotSection));
        var toDelete = idx >= 0
            ? ordered.Skip(idx).Select(x => x.Section).ToList()
            : [pivotSection];

        if (toDelete.Count == 0)
            return;

        RecordUndoSnapshot();
        foreach (var section in toDelete)
        {
            RemoveSectionFromCurrentParent(section);
            LoopingManager.SelectedLoopSections.Remove(section);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    private void RemoveOverflowSections(IReadOnlyList<LoopSection> overflow)
    {
        if (overflow.Count == 0)
            return;

        foreach (var section in overflow)
        {
            RemoveSectionFromCurrentParent(section);
            LoopingManager.SelectedLoopSections.Remove(section);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
    }

    private void RemoveSectionFromCurrentParent(LoopSection section)
    {
        if (section.Group is { } parentGroup)
        {
            parentGroup.Sections.Remove(section);
            return;
        }
        LoopingManager.Items.Remove(section);
    }

    public async Task AdjustActiveLoopStartTime(double delta, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        if (!section.StartTime.HasValue)
            return;

        var target = TimeSpan.FromSeconds(section.StartTime.Value.TotalSeconds + delta);
        await SetActiveLoopStartTimeAsync(target, save);
    }

    public async Task AdjustActiveLoopEndTime(double delta, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        if (!section.EndTime.HasValue)
            return;

        var target = TimeSpan.FromSeconds(section.EndTime.Value.TotalSeconds + delta);
        await SetActiveLoopEndTimeAsync(target, save);
    }

    public async Task SetActiveLoopStartTimeAsync(TimeSpan targetTime, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        if (save)
            RecordUndoSnapshot();

        if (IsRippleModeEnabled && Duration > TimeSpan.Zero && section.StartTime.HasValue && section.EndTime.HasValue)
        {
            var snap = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
            var result = LoopSectionEditEngine.ComputeRippleStart(snap, section, targetTime, Duration, LoopSection.MinDuration);
            LoopSectionEditEngine.ApplyResultTimes(result);
            RemoveOverflowSections(result.OverflowSections);
        }
        else
        {
            var clampedSeconds = Math.Clamp(targetTime.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds));
            if (section.EndTime.HasValue)
                clampedSeconds = Math.Min(clampedSeconds, section.EndTime.Value.TotalSeconds - LoopSection.MinDuration.TotalSeconds);
            clampedSeconds = Math.Max(0, clampedSeconds);
            section.StartTime = TimeSpan.FromSeconds(clampedSeconds);
        }

        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.Start);
        if (save)
            await SaveChangesAsync();
    }

    public async Task SetActiveLoopEndTimeAsync(TimeSpan targetTime, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        if (save)
            RecordUndoSnapshot();

        if (IsRippleModeEnabled && Duration > TimeSpan.Zero && section.StartTime.HasValue && section.EndTime.HasValue)
        {
            var snap = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
            var result = LoopSectionEditEngine.ComputeRippleEnd(snap, section, targetTime, Duration, LoopSection.MinDuration);
            LoopSectionEditEngine.ApplyResultTimes(result);
            RemoveOverflowSections(result.OverflowSections);
        }
        else
        {
            var clampedSeconds = Math.Clamp(targetTime.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds));
            if (section.StartTime.HasValue)
                clampedSeconds = Math.Max(clampedSeconds, section.StartTime.Value.TotalSeconds + LoopSection.MinDuration.TotalSeconds);
            section.EndTime = TimeSpan.FromSeconds(clampedSeconds);
        }

        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.End);
        if (save)
            await SaveChangesAsync();
    }

    // --- Interactive timeline drag transactions (boundary trim & body slide) ---

    public void BeginBoundaryDrag(LoopSection section, BoundaryEdge edge)
    {
        if (IsLocked)
            return;

        _dragUndoSnapshot = CaptureHistorySnapshot();
        _dragTimeSnapshot = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
        _dragActiveSection = section;
        _dragActiveEdge = edge;
        _dragPendingOverflow = [];
        _dragModifiedAnySection = false;
        _audioPreviewController.BeginDragScrub(section, edge, IsAudioPreviewEnabled);
    }

    public void UpdateBoundaryDrag(
        LoopSection section,
        BoundaryEdge edge,
        TimeSpan edgeTime,
        TimeSpan fallbackStart,
        TimeSpan fallbackEnd,
        KeyModifiers modifiers)
    {
        if (IsLocked)
            return;

        _dragActiveSection = section;
        _dragActiveEdge = edge;
        _dragModifiedAnySection = true;

        var useRipple = IsRippleModeEnabled && !modifiers.HasFlag(KeyModifiers.Alt) && _dragTimeSnapshot != null && Duration > TimeSpan.Zero;
        if (useRipple)
        {
            RippleEditResult result;
            if (modifiers.HasFlag(KeyModifiers.Control))
            {
                result = LoopSectionEditEngine.ComputeRollingSeam(
                    _dragTimeSnapshot!, section, edge, edgeTime, Duration, LoopSection.MinDuration);
            }
            else if (edge == BoundaryEdge.End)
            {
                result = LoopSectionEditEngine.ComputeRippleEnd(
                    _dragTimeSnapshot!, section, edgeTime, Duration, LoopSection.MinDuration);
            }
            else
            {
                result = LoopSectionEditEngine.ComputeRippleStart(
                    _dragTimeSnapshot!, section, edgeTime, Duration, LoopSection.MinDuration);
            }

            LoopSectionEditEngine.ApplyResultTimes(result);
            _dragPendingOverflow = result.OverflowSections;
        }
        else
        {
            // If user pressed Alt mid-drag after a ripple preview, restore neighbors first.
            if (_dragTimeSnapshot != null && _dragPendingOverflow.Count > 0)
            {
                foreach (var item in _dragTimeSnapshot)
                {
                    if (!ReferenceEquals(item.Section, section))
                    {
                        item.Section.StartTime = item.Start;
                        item.Section.EndTime = item.End;
                    }
                }

                _dragPendingOverflow = [];
            }

            ApplyRangeToSection(section, fallbackStart, fallbackEnd);
        }

        var actualEdge = (edge == BoundaryEdge.Start ? section.StartTime : section.EndTime) ?? edgeTime;
        _audioPreviewController.NotifyDragScrub(section, edge, actualEdge, IsAudioPreviewEnabled);
    }

    public async Task CompleteBoundaryDragAsync()
    {
        var section = _dragActiveSection;
        var edge = _dragActiveEdge;
        var overflow = _dragPendingOverflow;
        var undoSnap = _dragUndoSnapshot;
        var modified = _dragModifiedAnySection;

        _dragUndoSnapshot = null;
        _dragTimeSnapshot = null;
        _dragActiveSection = null;
        _dragActiveEdge = null;
        _dragPendingOverflow = [];
        _dragModifiedAnySection = false;

        if (overflow.Count > 0)
            RemoveOverflowSections(overflow);

        if (modified && undoSnap != null)
            PushHistorySnapshot(undoSnap);

        _audioPreviewController.EndDragScrub(section, edge, IsAudioPreviewEnabled);

        if (modified)
            await SaveChangesAsync();
    }

    public void BeginBodySlide(LoopSection section)
    {
        if (IsLocked)
            return;

        _dragUndoSnapshot = CaptureHistorySnapshot();
        _dragActiveSection = section;
        _dragActiveEdge = BoundaryEdge.Start;
        _dragModifiedAnySection = false;
        _audioPreviewController.BeginDragScrub(section, BoundaryEdge.Start, IsAudioPreviewEnabled);
    }

    public void UpdateBodySlide(LoopSection section, TimeSpan newStart, TimeSpan newEnd)
    {
        if (IsLocked)
            return;

        _dragModifiedAnySection = true;
        ApplyRangeToSection(section, newStart, newEnd);
        _audioPreviewController.NotifyDragScrub(section, BoundaryEdge.Start, newStart, IsAudioPreviewEnabled);
    }

    public async Task CompleteBodySlideAsync()
    {
        var section = _dragActiveSection;
        var undoSnap = _dragUndoSnapshot;
        var modified = _dragModifiedAnySection;

        _dragUndoSnapshot = null;
        _dragActiveSection = null;
        _dragActiveEdge = null;
        _dragModifiedAnySection = false;

        if (modified && undoSnap != null)
            PushHistorySnapshot(undoSnap);

        _audioPreviewController.EndDragScrub(section, BoundaryEdge.Start, IsAudioPreviewEnabled);

        if (modified)
            await SaveChangesAsync();
    }

    private static void ApplyRangeToSection(LoopSection section, TimeSpan newStart, TimeSpan newEnd)
    {
        if (newEnd <= newStart)
            return;

        // Update the expanding boundary first so StartTime < EndTime holds across both notifications.
        if (newEnd > section.EndTime)
        {
            section.EndTime = newEnd;
            section.StartTime = newStart;
        }
        else
        {
            section.StartTime = newStart;
            section.EndTime = newEnd;
        }
    }

    public void TestLoopSeam()
    {
        if (LoopingManager.SelectedLoopSections.Count != 1)
            return;

        _audioPreviewController.RequestSeamPreview(LoopingManager.SelectedLoopSections[0]);
    }

    // --- Fast selection (single, Ctrl-toggle, Shift-range, group) ---

    public void HandleSectionClicked(LoopSection section, KeyModifiers modifiers, bool seekIfSingle = true)
    {
        var selected = LoopingManager.SelectedLoopSections;

        if (modifiers.HasFlag(KeyModifiers.Shift) && _selectionAnchorSection != null)
        {
            var all = LoopingManager.AllLoopSections;
            var anchorIdx = IndexOfReference(all, _selectionAnchorSection);
            var targetIdx = IndexOfReference(all, section);
            if (anchorIdx >= 0 && targetIdx >= 0)
            {
                var lo = Math.Min(anchorIdx, targetIdx);
                var hi = Math.Max(anchorIdx, targetIdx);

                _isProgrammaticSelectionChange = true;
                try
                {
                    selected.Clear();
                    for (int i = lo; i <= hi; i++)
                        selected.Add(all[i]);
                }
                finally
                {
                    _isProgrammaticSelectionChange = false;
                }

                return;
            }
        }

        if (modifiers.HasFlag(KeyModifiers.Control) || LoopingManager.MultiLoopSectionModeActive)
        {
            _isProgrammaticSelectionChange = true;
            try
            {
                if (selected.Contains(section))
                    selected.Remove(section);
                else
                    selected.Add(section);
            }
            finally
            {
                _isProgrammaticSelectionChange = false;
            }

            _selectionAnchorSection = section;
            return;
        }

        _selectionAnchorSection = section;
        var alreadyOnly = selected.Count == 1 && ReferenceEquals(selected[0], section);
        if (alreadyOnly)
        {
            if (seekIfSingle)
                SeekToLoopSection(section);
        }
        else
        {
            SetSelectedLoopSection(section, isProgrammatic: !seekIfSingle);
        }
    }

    public void SelectGroupSections(LoopSectionGroup group, bool seekToStart = true)
    {
        if (group.Sections.Count == 0)
            return;

        _isProgrammaticSelectionChange = true;
        try
        {
            LoopingManager.SelectedLoopSections.Clear();
            foreach (var s in group.Sections)
                LoopingManager.SelectedLoopSections.Add(s);
        }
        finally
        {
            _isProgrammaticSelectionChange = false;
        }

        _selectionAnchorSection = group.Sections[0];
        if (seekToStart)
        {
            var earliest = group.Sections
                .Where(s => s.StartTime.HasValue)
                .MinBy(s => s.StartTime!.Value);
            if (earliest != null)
                SeekToLoopSection(earliest);
        }
    }

    private static int IndexOfReference(IReadOnlyList<LoopSection> list, LoopSection item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item))
                return i;
        }

        return -1;
    }

    // --- Undo / Redo ---

    private LoopItemsSnapshot CaptureHistorySnapshot() =>
        LoopItemsSnapshot.Capture(LoopingManager.Items, LoopingManager.SelectedLoopSections, IsRippleModeEnabled);

    private void RecordUndoSnapshot()
    {
        PushHistorySnapshot(CaptureHistorySnapshot());
    }

    private void PushHistorySnapshot(LoopItemsSnapshot snapshot)
    {
        _historyStack.PushUndo(snapshot);
        SyncUndoRedoFlags();
    }

    private void SyncUndoRedoFlags()
    {
        CanUndo = _historyStack.CanUndo;
        CanRedo = _historyStack.CanRedo;
    }

    private async Task UndoLoopEditAsync()
    {
        if (IsLocked || !_historyStack.CanUndo)
            return;

        var target = _historyStack.Undo(CaptureHistorySnapshot());
        if (target == null)
            return;

        await RestoreHistorySnapshotAsync(target);
    }

    private async Task RedoLoopEditAsync()
    {
        if (IsLocked || !_historyStack.CanRedo)
            return;

        var target = _historyStack.Redo(CaptureHistorySnapshot());
        if (target == null)
            return;

        await RestoreHistorySnapshotAsync(target);
    }

    private async Task RestoreHistorySnapshotAsync(LoopItemsSnapshot snapshot)
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        var restoredSelection = snapshot.RestoreInto(LoopingManager.Items);
        SetRippleModeInternal(snapshot.IsRippleModeEnabled);
        ApplyRestoredLoopSelection(restoredSelection);
        _selectionAnchorSection = restoredSelection.FirstOrDefault();
        SyncUndoRedoFlags();
        await SaveChangesAsync();
    }

    // --- Ripple Mode, Auto-Generate, Split/Punch, Merge & Gap Insertion ---

    private async Task ToggleRippleModeAsync()
    {
        if (VideoMedia == null)
            return;

        SetRippleModeInternal(!VideoMedia.IsRippleModeEnabled);
        await SaveChangesAsync();
    }

    private void SetRippleModeInternal(bool enabled)
    {
        if (VideoMedia == null)
            return;

        VideoMedia.IsRippleModeEnabled = enabled;
        if (VideoMedia.LinkedMediaId.HasValue && Song != null)
        {
            var linked = _mediaLinkService.GetLinkedMedia(VideoMedia, Song);
            if (linked != null)
                linked.IsRippleModeEnabled = enabled;
        }
    }

    public async Task AutoGenerateLoopSectionsAsync(AutoGenerateMode mode, double? lengthSecondsOverride = null)
    {
        if (IsLocked || Duration <= LoopSection.MinDuration)
            return;

        TimeSpan startTime;
        TimeSpan chunkLength;
        bool replaceExisting;

        if (mode == AutoGenerateMode.TileFromSelected)
        {
            if (LoopingManager.SelectedLoopSections.Count != 1)
                return;

            var seed = LoopingManager.SelectedLoopSections[0];
            if (!seed.StartTime.HasValue || !seed.EndTime.HasValue || seed.EndTime.Value - seed.StartTime.Value < LoopSection.MinDuration)
                return;

            startTime = seed.EndTime.Value;
            chunkLength = seed.EndTime.Value - seed.StartTime.Value;
            replaceExisting = false;
        }
        else
        {
            var seconds = Math.Clamp(lengthSecondsOverride ?? AutoGenerateLengthSeconds, LoopSection.MinDuration.TotalSeconds, 600.0);
            AutoGenerateLengthSeconds = seconds;
            _settingsService.Update(s => s.LastAutoGenerateLengthSeconds = seconds);

            startTime = mode == AutoGenerateMode.FromPlayhead ? CurrentTime : TimeSpan.Zero;
            chunkLength = TimeSpan.FromSeconds(seconds);
            replaceExisting = AutoGenerateReplaceExisting;
        }

        var nextNumber = replaceExisting ? 1 : LoopingManager.AllLoopSections.Count + 1;
        var generated = LoopSectionEditEngine.GenerateSections(
            startTime, Duration, chunkLength, LoopSection.MinDuration, nextNumber);
        if (generated.Count == 0)
            return;

        RecordUndoSnapshot();

        if (replaceExisting)
        {
            LoopingManager.Items.Clear();
            LoopingManager.SelectedLoopSections.Clear();
        }

        foreach (var section in generated)
            LoopingManager.Items.Add(section);

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        SetRippleModeInternal(true);
        SetSelectedLoopSection(generated[0], isProgrammatic: true);
        _selectionAnchorSection = generated[0];
        await SaveChangesAsync();
    }

    public async Task InsertGapAtTimeAsync(TimeSpan pivotTime, TimeSpan gapDuration, GapDirection direction)
    {
        if (IsLocked || Duration <= TimeSpan.Zero || gapDuration <= TimeSpan.Zero)
            return;

        var snap = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);
        if (snap.Count == 0)
            return;

        var result = LoopSectionEditEngine.ComputeInsertGap(
            snap, pivotTime, gapDuration, direction, Duration, LoopSection.MinDuration);

        RecordUndoSnapshot();
        LoopSectionEditEngine.ApplyResultTimes(result);
        RemoveOverflowSections(result.OverflowSections);
        await SaveChangesAsync();
    }

    public async Task SplitSectionAtTimeAsync(LoopSection section, TimeSpan splitTime)
    {
        if (IsLocked || !LoopSectionEditEngine.CanSplit(section, splitTime, LoopSection.MinDuration))
            return;

        RecordUndoSnapshot();
        var isAutoNamed = section.IsAutoNamed || LoopSectionNaming.IsLegacyAutoSectionName(section.Name);
        if (isAutoNamed)
            section.IsAutoNamed = true;

        var rightName = isAutoNamed
            ? string.Empty
            : LoopSectionNaming.FormatGroupedSectionName(section.Name, 2);
        var right = LoopSectionEditEngine.SplitSection(section, splitTime, LoopSection.MinDuration, rightName, isAutoNamed);
        if (right == null)
            return;

        if (section.Group is { } parentGroup)
        {
            var idx = parentGroup.Sections.IndexOf(section);
            parentGroup.Sections.Insert(idx >= 0 ? idx + 1 : parentGroup.Sections.Count, right);
        }
        else
        {
            var idx = LoopingManager.Items.IndexOf(section);
            LoopingManager.Items.Insert(idx >= 0 ? idx + 1 : LoopingManager.Items.Count, right);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        SetSelectedLoopSection(right, isProgrammatic: true);
        _selectionAnchorSection = right;
        await SaveChangesAsync();
    }

    private async Task SplitOrPunchAtPlayheadAsync()
    {
        if (IsLocked || Duration <= TimeSpan.Zero)
            return;

        var now = CurrentTime;
        var ordered = LoopSectionEditEngine.CaptureSnapshot(LoopingManager.AllLoopSections);

        // If the playhead is strictly inside a section (respecting MinDuration on both halves), split it.
        foreach (var item in ordered)
        {
            if (LoopSectionEditEngine.CanSplit(item.Section, now, LoopSection.MinDuration))
            {
                await SplitSectionAtTimeAsync(item.Section, now);
                return;
            }
        }

        // Otherwise punch a new section starting at the previous section's end (or playhead) so you can mark phrases live.
        RecordUndoSnapshot();
        var defaultLen = TimeSpan.FromSeconds(Math.Clamp(AutoGenerateLengthSeconds, LoopSection.MinDuration.TotalSeconds, 30.0));
        TimeSpan start = now;
        TimeSpan end = now + defaultLen;

        var preceding = ordered.LastOrDefault(x => x.End <= now);
        if (preceding.Section != null && now - preceding.End >= LoopSection.MinDuration)
        {
            start = preceding.End;
            end = now;
        }
        else if (end > Duration)
        {
            end = Duration;
        }

        if (end - start < LoopSection.MinDuration)
            return;

        var punched = new LoopSection
        {
            IsAutoNamed = true,
            StartTime = start,
            EndTime = end
        };

        LoopingManager.Items.Add(punched);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        SetSelectedLoopSection(punched, isProgrammatic: true);
        _selectionAnchorSection = punched;
        await SaveChangesAsync();
    }

    private async Task MergeSelectedSectionsAsync()
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count < 2)
            return;

        var selected = LoopingManager.SelectedLoopSections.ToList();
        var mergedSpan = LoopSectionEditEngine.ComputeMergedSpan(selected);
        if (!mergedSpan.HasValue)
            return;

        var allInOrder = LoopingManager.AllLoopSections.ToList();
        var ordered = selected.OrderBy(s => IndexOfReference(allInOrder, s)).ToList();
        var keeper = ordered[0];

        RecordUndoSnapshot();
        ApplyRangeToSection(keeper, mergedSpan.Value.Start, mergedSpan.Value.End);

        for (int i = 1; i < ordered.Count; i++)
        {
            RemoveSectionFromCurrentParent(ordered[i]);
            LoopingManager.SelectedLoopSections.Remove(ordered[i]);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        SetSelectedLoopSection(keeper, isProgrammatic: true);
        _selectionAnchorSection = keeper;
        await SaveChangesAsync();
    }

    private void TryRequestActiveBoundaryAudioPreview(BoundaryEdge edge)
    {
        if (!IsAudioPreviewEnabled || LoopingManager.SelectedLoopSections.Count != 1)
            return;
        _audioPreviewController.RequestAudioPreview(LoopingManager.SelectedLoopSections[0], edge);
    }

    public void RequestBoundaryAudioPreview(LoopSection section, BoundaryEdge edge)
    {
        if (!IsAudioPreviewEnabled)
            return;
        _audioPreviewController.RequestAudioPreview(section, edge);
    }

    public async Task SaveLoopSectionTimeAsync()
    {
        await SaveChangesAsync();
    }

    public enum DropKind { Before, After, IntoTop, IntoBottom }

    // Generalized drop handler. Source and target can be either a section or a group.
    // Cross-container moves are handled by removing from the current parent and inserting
    // into the new parent. Groups can only land at the top level (no nesting).
    public async Task ReorderItemAsync(ILoopItem source, ILoopItem target, DropKind kind)
    {
        if (ReferenceEquals(source, target))
            return;

        // Groups can only be placed at the top level — IntoTop/IntoBottom are not valid
        // when the source is a group and the target is also a group.
        if (source is LoopSectionGroup && target is LoopSectionGroup && (kind == DropKind.IntoTop || kind == DropKind.IntoBottom))
            return;

        // Snapshot original parent so we can no-op if nothing actually moves.
        var (origParent, origIndex) = LocateItem(source);
        if (origIndex < 0)
            return;

        // Compute destination parent and index BEFORE removing source.
        IList<ILoopItem>? destParentItems = null;
        IList<LoopSection>? destParentSections = null;
        int destIndex;

        switch (kind)
        {
            case DropKind.IntoTop:
            case DropKind.IntoBottom:
                if (target is not LoopSectionGroup grp || source is LoopSectionGroup)
                    return;
                destParentSections = grp.Sections;
                destIndex = kind == DropKind.IntoTop ? 0 : grp.Sections.Count;
                break;

            case DropKind.Before:
            case DropKind.After:
            default:
                var (tParent, tIdx) = LocateItem(target);
                if (tIdx < 0)
                    return;
                // The target's parent must be able to host the source.
                // If source is a group, target's parent must be top-level Items.
                if (source is LoopSectionGroup && tParent is not ObservableCollection<ILoopItem>)
                    return;
                if (tParent is ObservableCollection<ILoopItem> topLevel)
                {
                    destParentItems = topLevel;
                    destIndex = kind == DropKind.Before ? tIdx : tIdx + 1;
                }
                else if (tParent is ObservableCollection<LoopSection> groupSections && source is LoopSection)
                {
                    destParentSections = groupSections;
                    destIndex = kind == DropKind.Before ? tIdx : tIdx + 1;
                }
                else
                {
                    return;
                }
                break;
        }

        // Detect no-op moves (same parent, same effective index).
        if (destParentItems != null && ReferenceEquals(destParentItems, origParent))
        {
            var adjusted = origIndex < destIndex ? destIndex - 1 : destIndex;
            if (adjusted == origIndex)
                return;
        }
        if (destParentSections != null && ReferenceEquals(destParentSections, origParent))
        {
            var adjusted = origIndex < destIndex ? destIndex - 1 : destIndex;
            if (adjusted == origIndex)
                return;
        }

        // Remove from origin.
        RecordUndoSnapshot();
        if (origParent is ObservableCollection<ILoopItem> originItems)
            originItems.RemoveAt(origIndex);
        else if (origParent is ObservableCollection<LoopSection> originSections)
            originSections.RemoveAt(origIndex);
        else
            return;

        // Adjust destination index if removal shifted it.
        if (destParentItems != null && ReferenceEquals(destParentItems, origParent) && destIndex > origIndex)
            destIndex--;
        if (destParentSections != null && ReferenceEquals(destParentSections, origParent) && destIndex > origIndex)
            destIndex--;

        // Insert at destination.
        if (destParentItems != null)
            destParentItems.Insert(Math.Clamp(destIndex, 0, destParentItems.Count), source);
        else if (destParentSections != null && source is LoopSection ls)
        {
            LoopSectionNaming.AdoptLegacyAutoNameIfApplicable(ls);
            destParentSections.Insert(Math.Clamp(destIndex, 0, destParentSections.Count), ls);
        }

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    // Locates an item's parent collection (either Items or a group's Sections) and its index.
    private (object? Parent, int Index) LocateItem(ILoopItem item)
    {
        var topIdx = LoopingManager.Items.IndexOf(item);
        if (topIdx >= 0)
            return (LoopingManager.Items, topIdx);

        if (item is LoopSection section)
        {
            foreach (var i in LoopingManager.Items)
            {
                if (i is LoopSectionGroup g)
                {
                    var idx = g.Sections.IndexOf(section);
                    if (idx >= 0)
                        return (g.Sections, idx);
                }
            }
        }
        return (null, -1);
    }

    public void BeginTimecodeDrag()
    {
        if (IsLocked)
            return;

        _dragUndoSnapshot = CaptureHistorySnapshot();
    }

    public async Task CompleteTimecodeDragAsync()
    {
        if (_dragUndoSnapshot is { } snap)
        {
            _dragUndoSnapshot = null;
            PushHistorySnapshot(snap);
        }

        await SaveChangesAsync();
    }

    public void ApplyRestoredLoopSelection(IReadOnlyList<LoopSection> sections)
    {
        _isProgrammaticSelectionChange = true;
        try
        {
            LoopingManager.SelectedLoopSections = new ObservableCollection<LoopSection>(sections);
        }
        finally
        {
            _isProgrammaticSelectionChange = false;
        }
    }

    private void SetSelectedLoopSection(LoopSection loopSection, bool isProgrammatic = true)
    {
        _isProgrammaticSelectionChange = isProgrammatic;
        try
        {
            LoopingManager.SelectedLoopSections = [loopSection];
        }
        finally
        {
            _isProgrammaticSelectionChange = false;
        }
    }

    private async Task ToggleLockAsync()
    {
        if (VideoMedia == null)
            return;

        var newValue = !VideoMedia.IsLocked;
        VideoMedia.IsLocked = newValue;

        if (VideoMedia.LinkedMediaId.HasValue && Song != null)
        {
            var linked = _mediaLinkService.GetLinkedMedia(VideoMedia, Song);
            if (linked != null)
                linked.IsLocked = newValue;
        }

        await SaveChangesAsync();
    }

    private void OpenLinkModal()
    {
        if (Song == null || VideoMedia == null)
            return;

        var linkedMedia = _mediaLinkService.GetLinkedMedia(VideoMedia, Song);

        var availableMedia = Song.Media
            .OfType<VideoMediaBase>()
            .Where(m => m.Id != VideoMedia.Id && !m.LinkedMediaId.HasValue)
            .ToList();

        var currentMedia = VideoMedia;
        var currentSong = Song;

        var modalVm = new LinkMediaModalViewModel(currentMedia, availableMedia, linkedMedia)
        {
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        modalVm.ConfirmLinkCommand = ReactiveCommand.CreateFromTask(
            async () =>
            {
                if (modalVm.SelectedMedia == null)
                    return;

                var (primary, secondary) = modalVm.Direction == LinkDirection.CurrentIsPrimary
                    ? (currentMedia, modalVm.SelectedMedia)
                    : (modalVm.SelectedMedia, currentMedia);

                _mediaLinkService.Link(primary, secondary);
                await SaveChangesAsync();
                _modalService.CloseModal();
            },
            modalVm.WhenAnyValue(x => x.CanConfirmLink));

        modalVm.UnlinkCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            _mediaLinkService.Unlink(currentMedia, currentSong);
            await SaveChangesAsync();
            _modalService.CloseModal();
        });

        _modalService.ShowModal(modalVm);
    }

    public void Seek(TimeSpan time)
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        _player.SeekTo(time);
    }

    public void AdjustPlaybackRate(double delta)
    {
        var next = SpeedScrubMath.StepRate(PlaybackRate, delta, PlaybackDefaults.MinPlaybackRate, _player.MaxPlaybackRate);
        SetPlaybackRate(next);
    }

    public void SetPlaybackRate(double rate)
    {
        var clamped = Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, _player.MaxPlaybackRate);
        _player.SetPlaybackRate(Math.Round(clamped, 2, MidpointRounding.AwayFromZero));
    }

    public void AdjustVolume(double delta)
    {
        var maxVol = _player.MaxVolume;
        var next = Math.Clamp(Volume + delta, 0, maxVol);

        // Pause at 100% when stepping upward into the boost zone so users don't accidentally overshoot.
        if (maxVol > PlaybackDefaults.NominalMaxVolume && delta > 0 && Volume < PlaybackDefaults.NominalMaxVolume && next > PlaybackDefaults.NominalMaxVolume)
            next = PlaybackDefaults.NominalMaxVolume;

        Volume = next;
    }

    private void ToggleMute()
    {
        if (Volume > 0)
        {
            _previousVolume = Volume;
            Volume = 0;
        }
        else
        {
            var target = _previousVolume > 0 ? _previousVolume : PlaybackDefaults.Volume;
            Volume = Math.Clamp(target, 0, _player.MaxVolume);
        }
    }

    // ---------- Group commands ----------

    private async Task AddNewGroupAsync()
    {
        if (IsLocked)
            return;

        RecordUndoSnapshot();
        var group = new LoopSectionGroup
        {
            IsAutoNamed = true,
        };
        LoopingManager.Items.Add(group);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        BeginRenameGroup(group);
        await SaveChangesAsync();
    }

    private async Task GroupSelectedSectionsAsync()
    {
        if (IsLocked)
            return;

        var selected = LoopingManager.SelectedLoopSections.ToList();
        if (selected.Count == 0)
            return;

        RecordUndoSnapshot();

        // Determine where the new group should land: at the position of the first selected
        // section's top-level slot (if it's loose) or just before its current group.
        var firstSection = selected[0];
        var insertIdx = LoopingManager.Items.Count;
        if (firstSection.Group is { } existingGroup)
        {
            insertIdx = LoopingManager.Items.IndexOf(existingGroup);
        }
        else
        {
            var idx = LoopingManager.Items.IndexOf(firstSection);
            if (idx >= 0)
                insertIdx = idx;
        }

        var newGroup = new LoopSectionGroup
        {
            IsAutoNamed = true,
        };

        // Preserve relative order of selection across the existing flat layout.
        var allSectionsInOrder = LoopingManager.AllLoopSections.ToList();
        var ordered = selected.OrderBy(s => allSectionsInOrder.IndexOf(s)).ToList();

        // Detach each section from its current parent, then add to new group.
        foreach (var s in ordered)
        {
            if (s.Group is { } g)
                g.Sections.Remove(s);
            else
                LoopingManager.Items.Remove(s);
        }

        foreach (var s in ordered)
        {
            LoopSectionNaming.AdoptLegacyAutoNameIfApplicable(s);
            newGroup.Sections.Add(s);
        }

        // Clamp insert index since removals may have shifted it.
        insertIdx = Math.Clamp(insertIdx, 0, LoopingManager.Items.Count);
        LoopingManager.Items.Insert(insertIdx, newGroup);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);

        // Immediately enter inline rename so the user can type the group's name without extra clicks.
        BeginRenameGroup(newGroup);
        await SaveChangesAsync();
    }

    private async Task UngroupAsync(LoopSectionGroup group)
    {
        if (IsLocked)
            return;

        var idx = LoopingManager.Items.IndexOf(group);
        if (idx < 0)
            return;

        RecordUndoSnapshot();
        var sections = group.Sections.ToList();
        // Empty the group first so back-refs clear cleanly via LoopingManager subscriptions.
        for (int i = group.Sections.Count - 1; i >= 0; i--)
            group.Sections.RemoveAt(i);

        LoopingManager.Items.RemoveAt(idx);

        // Insert sections at the group's former position, preserving their relative order.
        for (int i = 0; i < sections.Count; i++)
            LoopingManager.Items.Insert(idx + i, sections[i]);

        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    private void TryDeleteGroup(LoopSectionGroup group)
    {
        if (IsLocked)
            return;

        var sectionCount = group.Sections.Count;
        var prompt = sectionCount == 0
            ? $"Delete the empty group \"{group.Name}\"?"
            : $"Delete the group \"{group.Name}\"? It contains {sectionCount} section{(sectionCount == 1 ? "" : "s")}.";

        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = prompt,
            CancelText = "Cancel",
        };

        if (sectionCount == 0)
        {
            confirmationVm.ConfirmText = "Delete";
            confirmationVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                await DeleteGroupAsync(group, deleteSections: false);
                _modalService.CloseModal();
            });
        }
        else
        {
            confirmationVm.ConfirmText = "Delete group only";
            confirmationVm.SecondaryConfirmText = "Delete group and sections";
            confirmationVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                await DeleteGroupAsync(group, deleteSections: false);
                _modalService.CloseModal();
            });
            confirmationVm.SecondaryConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                await DeleteGroupAsync(group, deleteSections: true);
                _modalService.CloseModal();
            });
        }

        confirmationVm.CancelCommand = ReactiveCommand.Create(_modalService.CloseModal);
        _modalService.ShowModal(confirmationVm);
    }

    private async Task DeleteGroupAsync(LoopSectionGroup group, bool deleteSections)
    {
        if (!deleteSections)
        {
            await UngroupAsync(group); // UngroupAsync already records Undo and saves
            return;
        }

        RecordUndoSnapshot();
        foreach (var s in group.Sections.ToList())
            LoopingManager.SelectedLoopSections.Remove(s);
        LoopingManager.Items.Remove(group);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);

        await SaveChangesAsync();
    }

    private void BeginRenameGroup(LoopSectionGroup group)
    {
        group.EditingName = group.Name;
        group.IsRenaming = true;
    }

    public async Task CommitRenameGroupAsync(LoopSectionGroup group)
    {
        var newName = group.EditingName?.Trim();
        group.IsRenaming = false;

        if (string.IsNullOrWhiteSpace(newName) || newName == group.Name)
            return;

        RecordUndoSnapshot();
        group.IsAutoNamed = false;
        group.Name = newName;
        foreach (var child in group.Sections)
            LoopSectionNaming.AdoptLegacyAutoNameIfApplicable(child);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    private async Task AutoNameGroupSectionsAsync(LoopSectionGroup group)
    {
        if (IsLocked || group.Sections.Count == 0)
            return;

        RecordUndoSnapshot();
        foreach (var child in group.Sections)
            child.IsAutoNamed = true;
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);
        await SaveChangesAsync();
    }

    public void CancelRenameGroup(LoopSectionGroup group)
    {
        group.IsRenaming = false;
        group.EditingName = group.Name;
    }

    private async Task ToggleGroupCollapsedAsync(LoopSectionGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        await SaveChangesAsync();
    }

    private async Task RemoveSectionFromGroupAsync(LoopSection section)
    {
        if (IsLocked || section.Group is not { } group)
            return;

        var groupIdx = LoopingManager.Items.IndexOf(group);
        if (groupIdx < 0)
            return;

        RecordUndoSnapshot();
        group.Sections.Remove(section);
        // Drop the section into the top-level just after its former group.
        LoopingManager.Items.Insert(groupIdx + 1, section);
        LoopSectionNaming.RefreshAutoNames(LoopingManager.Items);

        await SaveChangesAsync();
    }
}