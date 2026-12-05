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

    private readonly Func<Task> _saveSong; // Injected from the parent so that it can save changes
    private double _previousVolume = PlaybackDefaults.Volume; // Default restore point
    private readonly LoopBoundaryAudioPreviewController _audioPreviewController;
    public LoopingManager LoopingManager { get; }

    [Reactive] public Song? Song { get; set; }
    [Reactive] public VideoMediaBase? VideoMedia { get; set; }
    [ObservableAsProperty] public bool IsLinked { get; }
    [ObservableAsProperty] public bool CanManageLink { get; }
    [ObservableAsProperty] public string? LinkButtonTooltip { get; }
    [ObservableAsProperty] public bool IsLocked { get; }
    [ObservableAsProperty] public string? LockButtonTooltip { get; }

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
    public string SpeedControlTooltip => SupportsFinePlaybackRate
        ? "Playback Speed — drag horizontally to adjust (Shift for fine), double-click to reset to 1.00x, or scroll"
        : "Playback Speed — drag horizontally to adjust, double-click to reset to 1.00x, or scroll";

    // --- Intro tick signals (bound to VideoTimelineControl for glow animation) ---
    [Reactive] public int TickFiredCount { get; private set; }
    [Reactive] public bool IsLastTickFired { get; private set; }

    [Reactive] public bool IsAudioPreviewEnabled { get; set; }
    [Reactive] public VideoStoryboard? CurrentStoryboard { get; private set; }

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
    public ReactiveCommand<LoopSection, Unit> DeleteLoopSectionCommand { get; }
    public ReactiveCommand<Unit, Unit> ManageLinkCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleLockCommand { get; }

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
    public ReactiveCommand<LoopSectionGroup, Unit> BeginRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> CommitRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> CancelRenameGroupCommand { get; }
    public ReactiveCommand<LoopSectionGroup, Unit> ToggleGroupCollapsedCommand { get; }
    public ReactiveCommand<LoopSection, Unit> RemoveSectionFromGroupCommand { get; }

    private static readonly TimeSpan _loopStartSeekTolerance = TimeSpan.FromMilliseconds(250);

    // Volume points per keypress. The slider is square-law, so this is a fine ~2.5 points of slider
    // travel near full volume and a coarser jump down in the quiet end where the curve is steep.
    private const double _volumeHotkeyStep = 5.0;

    private CancellationTokenSource? _loopRestartCts;
    private bool IsLoopRestartInProgress => _loopRestartCts != null;
    private bool _isProgrammaticSelectionChange;
    private bool _syncingVolume;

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

    private static double VolumeToSlider(double vol) => Math.Pow(Math.Max(vol, 0) / 100.0, 0.5) * 100.0;
    private static double SliderToVolume(double pos)
    {
        var vol = Math.Pow(Math.Max(pos, 0) / 100.0, 2.0) * 100.0;
        return vol < 1.0 ? 0.0 : vol;  // Sub-1% volumes behave as 0 in the YT player, so snap cleanly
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
        _saveSong = onSaveRequired;
        _audioPreviewController = new LoopBoundaryAudioPreviewController(player, loopingManager, settingsService);
        Disposables.Add(_audioPreviewController);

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
        DeleteLoopSectionCommand = ReactiveCommand.Create<LoopSection>(TryDeleteLoopSection);
        // Deliberately ungated: HotkeyService marks the key handled before testing CanExecute, so a
        // gate here would swallow the keystroke instead of letting it fall through.
        ZoomToSelectedLoopCommand = ReactiveCommand.Create(() => { });
        ManageLinkCommand = ReactiveCommand.Create(OpenLinkModal);
        ToggleLockCommand = ReactiveCommand.CreateFromTask(ToggleLockAsync);

        AddNewGroupCommand = ReactiveCommand.CreateFromTask(AddNewGroupAsync);
        GroupSelectedSectionsCommand = ReactiveCommand.CreateFromTask(GroupSelectedSectionsAsync);
        UngroupCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(UngroupAsync);
        DeleteGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(TryDeleteGroup);
        BeginRenameGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(BeginRenameGroup);
        CommitRenameGroupCommand = ReactiveCommand.CreateFromTask<LoopSectionGroup>(CommitRenameGroupAsync);
        CancelRenameGroupCommand = ReactiveCommand.Create<LoopSectionGroup>(CancelRenameGroup);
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
        var newSection = new LoopSection
        {
            Name = $"Section {LoopingManager.AllLoopSections.Count + 1}",
            StartTime = CurrentTime,
            EndTime = CurrentTime.Add(TimeSpan.FromSeconds(3))
        };

        LoopingManager.Items.Add(newSection);
        SetSelectedLoopSection(newSection);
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

        section.Name = newName;
        await SaveChangesAsync();
    }

    public void CancelRename(LoopSection section)
    {
        section.IsRenaming = false;
        section.EditingName = section.Name;
    }

    private void TryDeleteLoopSection(LoopSection section)
    {
        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete the loop section \"{section.Name}\"?",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
                {
                    RemoveSectionFromCurrentParent(section);
                    LoopingManager.SelectedLoopSections.Remove(section);

                    await SaveChangesAsync();
                    _modalService.CloseModal();
                })
        };

        _modalService.ShowModal(confirmationVm);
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
        if (IsLocked)
            return;

        await AdjustActiveLoopTime(delta,
            section => section.StartTime,
            (section, time) => section.StartTime = time,
            (section, clampedTime) => section.EndTime.HasValue
                ? Math.Min(clampedTime, section.EndTime.Value.TotalSeconds - LoopSection.MinDuration.TotalSeconds)
                : clampedTime,
            save);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.Start);
    }

    public async Task AdjustActiveLoopEndTime(double delta, bool save = true)
    {
        if (IsLocked)
            return;

        await AdjustActiveLoopTime(delta,
            section => section.EndTime,
            (section, time) => section.EndTime = time,
            (section, clampedTime) => section.StartTime.HasValue
                ? Math.Max(clampedTime, section.StartTime.Value.TotalSeconds + LoopSection.MinDuration.TotalSeconds)
                : clampedTime,
            save);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.End);
    }

    public async Task SetActiveLoopStartTimeAsync(TimeSpan targetTime, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        var clampedSeconds = Math.Clamp(targetTime.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds));
        if (section.EndTime.HasValue)
            clampedSeconds = Math.Min(clampedSeconds, section.EndTime.Value.TotalSeconds - LoopSection.MinDuration.TotalSeconds);
        clampedSeconds = Math.Max(0, clampedSeconds);

        section.StartTime = TimeSpan.FromSeconds(clampedSeconds);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.Start);
        if (save)
            await SaveChangesAsync();
    }

    public async Task SetActiveLoopEndTimeAsync(TimeSpan targetTime, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        var clampedSeconds = Math.Clamp(targetTime.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds));
        if (section.StartTime.HasValue)
            clampedSeconds = Math.Max(clampedSeconds, section.StartTime.Value.TotalSeconds + LoopSection.MinDuration.TotalSeconds);

        section.EndTime = TimeSpan.FromSeconds(clampedSeconds);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.End);
        if (save)
            await SaveChangesAsync();
    }

    public async Task SetActiveLoopRangeAsync(TimeSpan startTime, TimeSpan endTime, BoundaryEdge activeEdge, bool save = true)
    {
        if (IsLocked || LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var maxSeconds = Math.Max(0, Duration.TotalSeconds);
        var startSec = Math.Clamp(startTime.TotalSeconds, 0, maxSeconds);
        var endSec = Math.Clamp(endTime.TotalSeconds, 0, maxSeconds);
        if (endSec <= startSec)
            return;

        var section = LoopingManager.SelectedLoopSections[0];
        var newStart = TimeSpan.FromSeconds(startSec);
        var newEnd = TimeSpan.FromSeconds(endSec);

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

        TryRequestActiveBoundaryAudioPreview(activeEdge);
        if (save)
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
            destParentSections.Insert(Math.Clamp(destIndex, 0, destParentSections.Count), ls);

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

    private async Task AdjustActiveLoopTime(
        double delta,
        Func<LoopSection, TimeSpan?> timeGetter,
        Action<LoopSection, TimeSpan> timeSetter,
        Func<LoopSection, double, double> boundaryConstraint,
        bool save = true)
    {
        if (LoopingManager.SelectedLoopSections.Count != 1)
            return;

        var loopSection = LoopingManager.SelectedLoopSections[0];
        var currentTime = timeGetter(loopSection);

        if (!currentTime.HasValue)
            return;

        var newTimeSeconds = currentTime.Value.TotalSeconds + delta;
        var clampedTimeSeconds = Math.Max(0, Math.Min(newTimeSeconds, Duration.TotalSeconds));

        // Apply boundary constraint (e.g., start < end)
        clampedTimeSeconds = boundaryConstraint(loopSection, clampedTimeSeconds);

        if (clampedTimeSeconds != currentTime.Value.TotalSeconds)
        {
            timeSetter(loopSection, TimeSpan.FromSeconds(clampedTimeSeconds));
            if (save)
                await SaveChangesAsync();
        }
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
        SetPlaybackRate(PlaybackRate + delta);
    }

    public void SetPlaybackRate(double rate)
    {
        var clamped = Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.MaxPlaybackRate);
        _player.SetPlaybackRate(Math.Round(clamped, 2, MidpointRounding.AwayFromZero));
    }

    public void AdjustVolume(double delta)
    {
        Volume = Math.Clamp(Volume + delta, 0, 100);
    }

    private void ToggleMute()
    {
        if (Volume > 0)
        {
            _previousVolume = Volume;
            AdjustVolume(-100); // Force to 0
        }
        else
        {
            var target = _previousVolume > 0 ? _previousVolume : PlaybackDefaults.Volume;
            Volume = target;
        }
    }

    // ---------- Group commands ----------

    private async Task AddNewGroupAsync()
    {
        if (IsLocked)
            return;

        var existingGroupCount = LoopingManager.Items.OfType<LoopSectionGroup>().Count();
        var group = new LoopSectionGroup
        {
            Name = $"Group {existingGroupCount + 1}",
        };
        LoopingManager.Items.Add(group);
        await SaveChangesAsync();
    }

    private async Task GroupSelectedSectionsAsync()
    {
        if (IsLocked)
            return;

        var selected = LoopingManager.SelectedLoopSections.ToList();
        if (selected.Count == 0)
            return;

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

        var groupCount = LoopingManager.Items.OfType<LoopSectionGroup>().Count();
        var newGroup = new LoopSectionGroup
        {
            Name = $"Group {groupCount + 1}",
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
            newGroup.Sections.Add(s);

        // Clamp insert index since removals may have shifted it.
        insertIdx = Math.Clamp(insertIdx, 0, LoopingManager.Items.Count);
        LoopingManager.Items.Insert(insertIdx, newGroup);

        await SaveChangesAsync();
    }

    private async Task UngroupAsync(LoopSectionGroup group)
    {
        if (IsLocked)
            return;

        var idx = LoopingManager.Items.IndexOf(group);
        if (idx < 0)
            return;

        var sections = group.Sections.ToList();
        // Empty the group first so back-refs clear cleanly via LoopingManager subscriptions.
        for (int i = group.Sections.Count - 1; i >= 0; i--)
            group.Sections.RemoveAt(i);

        LoopingManager.Items.RemoveAt(idx);

        // Insert sections at the group's former position, preserving their relative order.
        for (int i = 0; i < sections.Count; i++)
            LoopingManager.Items.Insert(idx + i, sections[i]);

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
            await UngroupAsync(group); // UngroupAsync already saves
            return;
        }

        foreach (var s in group.Sections.ToList())
            LoopingManager.SelectedLoopSections.Remove(s);
        LoopingManager.Items.Remove(group);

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

        group.Name = newName;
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

        group.Sections.Remove(section);
        // Drop the section into the top-level just after its former group.
        LoopingManager.Items.Insert(groupIdx + 1, section);

        await SaveChangesAsync();
    }
}