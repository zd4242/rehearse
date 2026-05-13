using Avalonia.Input;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Features.Shared.Modals.LinkMedia;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;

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
    private readonly ILoggingService _loggingService;
    private readonly IMediaLinkService _mediaLinkService;

    private readonly Func<Task> _onSaveRequired; // Injected from the parent so that it can save changes
    private double _previousVolume = YouTubeVideoPlayerViewModel._defaultVolume; // Default restore point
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
    [Reactive] public double Volume { get; set; } = YouTubeVideoPlayerViewModel._defaultVolume;
    [Reactive] public double SliderPosition { get; set; }
    [ObservableAsProperty] public bool IsMuted { get; }
    [ObservableAsProperty] public string? StatusText { get; }
    [ObservableAsProperty] public bool AreControlsEnabled { get; }

    // --- Intro tick signals (bound to VideoTimelineControl for glow animation) ---
    [Reactive] public int TickFiredCount { get; private set; }
    [Reactive] public bool IsLastTickFired { get; private set; }

    [Reactive] public bool IsAudioPreviewEnabled { get; set; }

    // --- Commands ---
    public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipBackwardCommand { get; }
    public ReactiveCommand<Unit, Unit> IncreasePlaybackRateCommand { get; }
    public ReactiveCommand<Unit, Unit> DecreasePlaybackRateCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleMuteCommand { get; }

    // Looping Commands
    public ReactiveCommand<Unit, Unit> SetLoopStartCommand { get; }
    public ReactiveCommand<Unit, Unit> SetLoopEndCommand { get; }
    public ReactiveCommand<Unit, Unit> RestartLoopCommand { get; }
    public ReactiveCommand<Unit, Unit> AddNewLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> BeginRenameLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> CommitRenameLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> CancelRenameLoopSectionCommand { get; }
    public ReactiveCommand<LoopSection, Unit> DeleteLoopSectionCommand { get; }
    public ReactiveCommand<Unit, Unit> ManageLinkCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleLockCommand { get; }

    private bool _loopRestartInProgress;
    private bool _isProgrammaticSelectionChange;
    private bool _syncingVolume;

    public Action<Action>? AutoTrackSelectionWrapper { get; set; }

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
        ILoggingService loggingService,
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
        _loggingService = loggingService;
        _mediaLinkService = mediaLinkService;
        _onSaveRequired = onSaveRequired;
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
            .ObserveOn(RxApp.MainThreadScheduler)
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

        _player.IsReady
            .ToPropertyEx(this, x => x.AreControlsEnabled)
            .DisposeWith(Disposables);

        _player.PlaybackStatusText
            .ToPropertyEx(this, x => x.StatusText)
            .DisposeWith(Disposables);

        _player.CanControlPlayer
            .ToPropertyEx(this, x => x.AreControlsEnabled)
            .DisposeWith(Disposables);

        // Setup Playback Commands
        PlayPauseCommand = ReactiveCommand.Create(() =>
        {
            _audioPreviewController.EndAudioPreviewIfActive();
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

        // Setup Looping Commands
        var canSetLoopTimes = this.WhenAnyValue(
             x => x.LoopingManager.SingleActiveLoopSection)
             .ObserveOn(RxApp.MainThreadScheduler);

        SetLoopStartCommand = ReactiveCommand.CreateFromTask(SetLoopStartAsync, canSetLoopTimes);
        SetLoopEndCommand = ReactiveCommand.CreateFromTask(SetLoopEndAsync, canSetLoopTimes);
        RestartLoopCommand = ReactiveCommand.CreateFromTask(RestartLoopAsync);
        AddNewLoopSectionCommand = ReactiveCommand.CreateFromTask(AddNewLoopSectionAsync);
        BeginRenameLoopSectionCommand = ReactiveCommand.Create<LoopSection>(BeginRenameLoopSection);
        CommitRenameLoopSectionCommand = ReactiveCommand.CreateFromTask<LoopSection>(CommitRenameAsync);
        CancelRenameLoopSectionCommand = ReactiveCommand.Create<LoopSection>(CancelRename);
        DeleteLoopSectionCommand = ReactiveCommand.Create<LoopSection>(TryDeleteLoopSection);
        ManageLinkCommand = ReactiveCommand.Create(OpenLinkModal);
        ToggleLockCommand = ReactiveCommand.CreateFromTask(ToggleLockAsync);

        // Looping time check - restart loop if looping active
        // Suppressed while a boundary audio preview is active — the preview controller drives
        // its own short-window loop and restores playback when the user settles.
        this.WhenAnyValue(x => x.CurrentTime)
            .Where(_ => LoopingManager.LoopingActive
                        && !_loopRestartInProgress
                        && !LoopingManager.IsAudioPreviewingBoundary
                        && LoopingManager.LoopingStartTime != null)
            .Where(time => time > LoopingManager.LoopingEndTime || time < LoopingManager.LoopingStartTime)
            .Subscribe(async _ => await RestartLoopAsync())
            .DisposeWith(Disposables);

        // Looping time check - Make selected loop section UI track the video's time (when looping not active)
        this.WhenAnyValue(x => x.CurrentTime)
            .Where(_ => !LoopingManager.LoopingActive
                        && !LoopingManager.MultiLoopSectionModeActive
                        && !LoopingManager.IsAudioPreviewingBoundary)
            .Where(time => LoopingManager.SelectedLoopSections.Count == 0
                           || (LoopingManager.LoopingEndTime != null
                               && (time > LoopingManager.LoopingEndTime || time < LoopingManager.LoopingStartTime)))
            .Throttle(TimeSpan.FromMilliseconds(50), RxApp.MainThreadScheduler)
            .Subscribe(time =>
            {
                var sections = LoopingManager.LoopSections;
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
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // left arrow -> restart loop
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Left),
                RestartLoopCommand
            ).DisposeWith(d);

            // '<' -> slow down playback rate
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemComma, KeyModifiers.Shift),
                DecreasePlaybackRateCommand
            ).DisposeWith(d);

            // '>' -> speed up playback rate
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemPeriod, KeyModifiers.Shift),
                IncreasePlaybackRateCommand
            ).DisposeWith(d);

            // 'J' -> skip backwards
            hotkeyService.RegisterKey(
                new KeyGesture(Key.J),
                SkipBackwardCommand
            ).DisposeWith(d);

            // space or 'K' -> play/pause
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Space), new KeyGesture(Key.K)],
                PlayPauseCommand
            ).DisposeWith(d);

            // 'L' -> skip forward
            hotkeyService.RegisterKey(
                new KeyGesture(Key.L),
                SkipForwardCommand
            ).DisposeWith(d);

            // 'M' -> skip forward
            hotkeyService.RegisterKey(
                new KeyGesture(Key.M),
                ToggleMuteCommand
            ).DisposeWith(d);
        });
    }

    private async Task SetLoopStartAsync()
    {
        if (IsLocked)
            return;

        if (LoopingManager.SelectedLoopSections.Count == 1)
        {
            LoopingManager.SelectedLoopSections[0].StartTime = CurrentTime;

            // Notify parent to save
            await _onSaveRequired();
        }
    }

    private async Task SetLoopEndAsync()
    {
        if (IsLocked)
            return;

        if (LoopingManager.SelectedLoopSections.Count == 1)
        {
            LoopingManager.SelectedLoopSections[0].EndTime = CurrentTime;

            // Notify parent to save
            await _onSaveRequired();
        }
    }

    public void SeekToLoopSection(LoopSection section)
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        if (section.StartTime.HasValue)
            _player.SeekTo(section.StartTime.Value);
    }

    private async Task RestartLoopAsync()
    {
        _audioPreviewController.EndAudioPreviewIfActive();
        if (_loopRestartInProgress || LoopingManager.SelectedLoopSections.Count == 0)
            return;

        var startTime = LoopingManager.SelectedLoopSections.Min(x => x.StartTime);
        if (startTime == null)
            return;

        _loopRestartInProgress = true;

        _player.SeekTo(startTime.Value);

        if (LoopingManager.PlayLoopIntroTicks && LoopingManager.NumLoopIntroTicks > 0)
        {
            _player.Pause();
            await _audioPlaybackService.PlayMetronomeTicksAsync(
                LoopingManager.NumLoopIntroTicks, 700,
                onTickFired: (i, total) => Dispatcher.UIThread.Post(() =>
                {
                    IsLastTickFired = i == total - 1;
                    TickFiredCount++;
                }));
            // Downbeat flash — fires exactly when video resumes
            Dispatcher.UIThread.Post(() =>
            {
                IsLastTickFired = true;
                TickFiredCount++;
            });
            _player.Play();
        }

        _loopRestartInProgress = false;
    }

    private async Task AddNewLoopSectionAsync()
    {
        var newSection = new LoopSection
        {
            Name = $"Section {LoopingManager.LoopSections.Count + 1}",
            StartTime = CurrentTime,
            EndTime = CurrentTime.Add(TimeSpan.FromSeconds(3))
        };

        LoopingManager.LoopSections.Add(newSection);
        SetSelectedLoopSection(newSection);
        await _onSaveRequired();
    }

    private void BeginRenameLoopSection(LoopSection section)
    {
        section.EditingName = section.Name;
        section.IsRenaming = true;
    }

    public async Task CommitRenameAsync(LoopSection section)
    {
        var newName = section.EditingName?.Trim();
        section.IsRenaming = false;

        if (string.IsNullOrWhiteSpace(newName) || newName == section.Name)
            return;

        try
        {
            section.Name = newName;
            await _onSaveRequired();
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to rename loop section: {ex.Message}");
            _loggingService.Error("Failed to save loop section name", ex);
        }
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
                    try
                    {
                        LoopingManager.LoopSections.Remove(section);
                        LoopingManager.SelectedLoopSections.Remove(section);

                        await _onSaveRequired();
                        _modalService.CloseModal();
                    }
                    catch (Exception ex)
                    {
                        _notificationService.ShowError($"Failed to delete: {ex.Message}");
                        _loggingService.Error("Failed to delete loop section", ex);
                    }
                })
        };

        _modalService.ShowModal(confirmationVm);
    }

    private const double _minLoopDurationSeconds = 0.5;

    public async Task AdjustActiveLoopStartTime(double delta)
    {
        if (IsLocked)
            return;

        await AdjustActiveLoopTime(delta,
            section => section.StartTime,
            (section, time) => section.StartTime = time,
            (section, clampedTime) => section.EndTime.HasValue
                ? Math.Min(clampedTime, section.EndTime.Value.TotalSeconds - _minLoopDurationSeconds)
                : clampedTime);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.Start);
    }

    public async Task AdjustActiveLoopEndTime(double delta)
    {
        if (IsLocked)
            return;

        await AdjustActiveLoopTime(delta,
            section => section.EndTime,
            (section, time) => section.EndTime = time,
            (section, clampedTime) => section.StartTime.HasValue
                ? Math.Max(clampedTime, section.StartTime.Value.TotalSeconds + _minLoopDurationSeconds)
                : clampedTime);
        TryRequestActiveBoundaryAudioPreview(BoundaryEdge.End);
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
        await _onSaveRequired();
    }

    public async Task ReorderLoopSectionAsync(LoopSection source, LoopSection target, bool insertBefore)
    {
        if (source == target)
            return;

        var sections = LoopingManager.LoopSections;
        var sourceIdx = sections.IndexOf(source);
        var targetIdx = sections.IndexOf(target);
        if (sourceIdx < 0 || targetIdx < 0)
            return;

        // Move(fromIdx, toIdx) removes the item first, so toIdx is in the post-removal array.
        // If source precedes target, removing source shifts target down by one.
        var toIdx = insertBefore
            ? (sourceIdx < targetIdx ? targetIdx - 1 : targetIdx)
            : (sourceIdx < targetIdx ? targetIdx : targetIdx + 1);

        if (sourceIdx == toIdx)
            return;

        sections.Move(sourceIdx, toIdx);
        await _onSaveRequired();
    }

    private async Task AdjustActiveLoopTime(
        double delta,
        Func<LoopSection, TimeSpan?> timeGetter,
        Action<LoopSection, TimeSpan> timeSetter,
        Func<LoopSection, double, double> boundaryConstraint)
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
            await _onSaveRequired();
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

        await _onSaveRequired();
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
                await _onSaveRequired();
                _modalService.CloseModal();
            },
            modalVm.WhenAnyValue(x => x.CanConfirmLink));

        modalVm.UnlinkCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            _mediaLinkService.Unlink(currentMedia, currentSong);
            await _onSaveRequired();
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
        // Minimum 0.1, maximum 2.0
        _player.SetPlaybackRate(Math.Min(Math.Max(0.1, PlaybackRate + delta), 2.0));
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
            var target = _previousVolume > 0 ? _previousVolume : YouTubeVideoPlayerViewModel._defaultVolume;
            Volume = target;
        }
    }
}