using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Shared;

public abstract class VideoPlayerViewModelBase<TMedia> : ViewModelBase, IMediaPlayerAdapter, IVideoPlayerViewModel
    where TMedia : VideoMediaBase
{
    private static readonly TimeSpan _playbackPositionSaveInterval = TimeSpan.FromSeconds(5);

    [Reactive] public Song? Song { get; set; }
    [Reactive] public TMedia? Media { get; set; }
    [Reactive] public MediaControlsViewModel MediaControlsViewModel { get; private set; }

    protected LoopingManager LoopingManager { get; }
    private readonly ISongDataService _songDataService;
    private readonly ISettingsService _settingsService;
    private readonly ISongStateService _songStateService;

    // --- STATE PROPERTIES ---
    // Subclasses write to these properties, on the UI thread, to drive the adapter observables.
    // Fody handles the INotifyPropertyChanged boilerplate.
    [Reactive] protected TimeSpan InternalCurrentTime { get; set; }
    [Reactive] protected TimeSpan InternalDuration { get; set; }
    [Reactive] protected bool InternalIsPlaying { get; set; }
    [Reactive] protected bool InternalIsReady { get; set; }
    [Reactive] protected double InternalPlaybackRate { get; set; }
    [Reactive] protected string InternalStatusText { get; set; }
    [Reactive] protected double InternalVolume { get; set; }

    [Reactive] protected bool HasConfiguredState { get; private set; }
    protected VideoPlaybackRestorePlan? InitialRestorePlan { get; private set; }
    protected bool IsRestoringState { get; set; }

    protected virtual double DefaultVolume => 100;

    private bool ShouldPersistVideoState =>
        _settingsService.Current is { RememberSongState: true, RememberVideoPlaybackState: true };

    private bool CanPersistLiveState =>
        HasConfiguredState && !IsRestoringState && Song != null && Media != null && ShouldPersistVideoState;

    // --- IMediaPlayerAdapter Implementation ---
    public IObservable<TimeSpan> CurrentTime => this.WhenAnyValue(x => x.InternalCurrentTime);
    public IObservable<TimeSpan> Duration => this.WhenAnyValue(x => x.InternalDuration);
    public IObservable<bool> IsPlaying => this.WhenAnyValue(x => x.InternalIsPlaying);
    public IObservable<bool> IsReady => this.WhenAnyValue(x => x.InternalIsReady);
    public IObservable<double> PlaybackRate => this.WhenAnyValue(x => x.InternalPlaybackRate);
    public IObservable<string> PlaybackStatusText => this.WhenAnyValue(x => x.InternalStatusText);
    public IObservable<double> Volume => this.WhenAnyValue(x => x.InternalVolume);
    public virtual IObservable<bool> CanControlPlayer => IsReady;
    public virtual bool SupportsFinePlaybackRate => false;
    public virtual bool SupportsLiveScrubSeek => false;
    public virtual bool UsesLinearVolumeSlider => false;
    public virtual double MaxVolume => PlaybackDefaults.NominalMaxVolume;
    public virtual double MaxPlaybackRate => PlaybackDefaults.NominalMaxPlaybackRate;

    // Compensates for the window-level LayoutTransformControl so native video controls
    // (WebView, VideoView) are sized to their correct physical bounds at any zoom level.
    [Reactive] public double InverseUiScale { get; private set; }

    public abstract void Play();
    public abstract void Pause();
    public abstract void SeekTo(TimeSpan time);
    public virtual void SeekPausedTo(TimeSpan time)
    {
        Pause();
        SeekTo(time);
    }
    public abstract void SetPlaybackRate(double rate);
    public virtual void SetVolume(double volume)
    {
        InternalVolume = volume;
    }

    public void ConfigureInitialState(VideoMediaState? savedState, bool isInitiallySelectedTab)
    {
        var effectiveSavedState = ShouldPersistVideoState ? savedState : null;
        var availableSections = Media?.AllLoopSections.ToList() ?? [];
        var plan = VideoPlaybackRestorePlan.Resolve(
            effectiveSavedState,
            _settingsService.Current,
            availableSections,
            DefaultVolume,
            isInitiallySelectedTab,
            MaxVolume,
            MaxPlaybackRate);

        InitialRestorePlan = plan;
        IsRestoringState = true;
        MediaControlsViewModel.SuppressAutoTrackSelection = true;

        try
        {
            if (Media != null && !ReferenceEquals(LoopingManager.Items, Media.Items))
                LoopingManager.Items = Media.Items;

            LoopingManager.MultiLoopSectionModeActive = plan.MultiLoopSectionModeActive;
            LoopingManager.PlayLoopIntroTicks = plan.PlayLoopIntroTicks;
            LoopingManager.NumLoopIntroTicks = plan.NumLoopIntroTicks;
            MediaControlsViewModel.ApplyRestoredLoopSelection(plan.SelectedSections);
            LoopingManager.LoopingActive = plan.LoopingActive;

            InternalPlaybackRate = plan.PlaybackRate;
            InternalVolume = plan.Volume;
            InternalCurrentTime = plan.ResolveStartPosition(InternalDuration);

            OnInitialStateConfigured(plan);
            HasConfiguredState = true;
        }
        finally
        {
            IsRestoringState = false;
        }
    }

    protected virtual void OnInitialStateConfigured(VideoPlaybackRestorePlan plan)
    {
    }

    public void CaptureState(VideoMediaState target)
    {
        if (!HasConfiguredState)
            return;

        target.PositionSeconds = Math.Round(Math.Max(0, InternalCurrentTime.TotalSeconds), 2);
        target.PlaybackRate = Math.Round(InternalPlaybackRate, 2);
        target.Volume = Math.Round(Math.Clamp(InternalVolume, 0, MaxVolume), 1);
        target.LoopingActive = LoopingManager.LoopingActive;
        target.MultiLoopSectionModeActive = LoopingManager.MultiLoopSectionModeActive;
        target.SelectedLoopSectionIds = LoopingManager.SelectedLoopSections.Select(s => s.Id).ToList();
        target.PlayLoopIntroTicks = LoopingManager.PlayLoopIntroTicks;
        target.NumLoopIntroTicks = LoopingManager.NumLoopIntroTicks;
    }

    protected void PersistPositionNow(TimeSpan position)
    {
        if (!CanPersistLiveState)
            return;

        var seconds = Math.Round(Math.Max(0, position.TotalSeconds), 2);
        UpdatePersistedVideoState(v => v.PositionSeconds = seconds);
    }

    private void UpdatePersistedVideoState(Action<VideoMediaState> mutate)
    {
        if (!CanPersistLiveState || Song == null || Media == null)
            return;

        var songId = Song.Id;
        var mediaId = Media.Id;
        _songStateService.UpdateSongState(songId, songState =>
        {
            var videoState = songState.GetOrCreateVideoState(mediaId);
            mutate(videoState);
        });
    }

    /// <summary>
    /// Persists the song this player belongs to. Failures propagate for the caller to report.
    /// </summary>
    protected async Task SaveSongAsync()
    {
        if (Song != null)
            await _songDataService.SaveSongAsync(Song);
    }

    protected VideoPlayerViewModelBase(
        ISongDataService songDataService,
        ISettingsService settingsService,
        ISongStateService songStateService,
        MediaControlsFactory mediaControlsFactory)
    {
        _songDataService = songDataService;
        _settingsService = settingsService;
        _songStateService = songStateService;
        LoopingManager = new LoopingManager().DisposeWith(Disposables);

        InverseUiScale = 1.0 / settingsService.Current.UiScale;
        settingsService.SettingsChanged
            .Select(s => 1.0 / s.UiScale)
            .DistinctUntilChanged()
            .Subscribe(scale => InverseUiScale = scale)
            .DisposeWith(Disposables);

        InternalPlaybackRate = 1.0;
        InternalStatusText = "Loading...";
        InternalVolume = 100;

        // 1. Initialize Media Controls with a unified Save strategy
        MediaControlsViewModel = mediaControlsFactory(this, LoopingManager, SaveSongAsync);
        MediaControlsViewModel.DisposeWith(Disposables);

        // 2. Common Logic: Sync the Items collection when Media changes or when the Items
        // collection reference on the media is replaced (e.g., when a link is established).
        this.WhenAnyValue(x => x.Media)
            .Select(m => m != null
                ? m.WhenAnyValue(x => x.Items)
                : Observable.Return<ObservableCollection<ILoopItem>>([]))
            .Switch()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(items =>
            {
                if (ReferenceEquals(LoopingManager.Items, items))
                    return;

                LoopingManager.Items = items;
                var firstSection = LoopingManager.AllLoopSections.FirstOrDefault();
                MediaControlsViewModel.ApplyRestoredLoopSelection(firstSection != null ? [firstSection] : []);
            })
            .DisposeWith(Disposables);

        // 3. Keep MediaControlsViewModel in sync with the current Song and Media so it can
        // expose link management without needing its own references injected at construction.
        this.WhenAnyValue(x => x.Song)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(song => MediaControlsViewModel.Song = song)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(media => MediaControlsViewModel.VideoMedia = media)
            .DisposeWith(Disposables);

        SetUpStatePersistenceObservables();
    }

    private void SetUpStatePersistenceObservables()
    {
        this.WhenAnyValue(x => x.InternalPlaybackRate)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(rate => UpdatePersistedVideoState(v => v.PlaybackRate = Math.Round(rate, 2)))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.InternalVolume)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(vol => UpdatePersistedVideoState(v => v.Volume = Math.Round(Math.Clamp(vol, 0, MaxVolume), 1)))
            .DisposeWith(Disposables);

        LoopingManager.WhenAnyValue(x => x.LoopingActive)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(active => UpdatePersistedVideoState(v => v.LoopingActive = active))
            .DisposeWith(Disposables);

        LoopingManager.WhenAnyValue(x => x.MultiLoopSectionModeActive)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(multi => UpdatePersistedVideoState(v => v.MultiLoopSectionModeActive = multi))
            .DisposeWith(Disposables);

        LoopingManager.WhenAnyValue(x => x.PlayLoopIntroTicks)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(play => UpdatePersistedVideoState(v => v.PlayLoopIntroTicks = play))
            .DisposeWith(Disposables);

        LoopingManager.WhenAnyValue(x => x.NumLoopIntroTicks)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(count => UpdatePersistedVideoState(v => v.NumLoopIntroTicks = count))
            .DisposeWith(Disposables);

        LoopingManager.WhenAnyValue(x => x.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null)
                    return Observable.Return(Unit.Default);

                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default);
            })
            .Switch()
            .Skip(1)
            .Subscribe(_ =>
            {
                var ids = LoopingManager.SelectedLoopSections.Select(s => s.Id).ToList();
                UpdatePersistedVideoState(v => v.SelectedLoopSectionIds = ids);
            })
            .DisposeWith(Disposables);

        // Persist position immediately when playback pauses/stops.
        this.WhenAnyValue(x => x.InternalIsPlaying)
            .Buffer(2, 1)
            .Where(pair => pair.Count == 2 && pair[0] && !pair[1])
            .Subscribe(_ => PersistPositionNow(InternalCurrentTime))
            .DisposeWith(Disposables);

        // Periodically checkpoint playback position while playing.
        this.WhenAnyValue(x => x.InternalCurrentTime)
            .Where(_ => InternalIsPlaying && CanPersistLiveState)
            .Sample(_playbackPositionSaveInterval, RxApp.MainThreadScheduler)
            .Subscribe(PersistPositionNow)
            .DisposeWith(Disposables);
    }
}
