using System.Collections.ObjectModel;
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

public abstract class VideoPlayerViewModelBase<TMedia> : ViewModelBase, IMediaPlayerAdapter
    where TMedia : VideoMediaBase
{
    [Reactive] public Song? Song { get; set; }
    [Reactive] public TMedia? Media { get; set; }
    [Reactive] public MediaControlsViewModel MediaControlsViewModel { get; private set; }
    
    private LoopingManager LoopingManager { get; }

    // --- STATE PROPERTIES (New) ---
    // Subclasses just write to these properties.
    // Fody handles the INotifyPropertyChanged boilerplate.
    [Reactive] protected TimeSpan InternalCurrentTime { get; set; }
    [Reactive] protected TimeSpan InternalDuration { get; set; }
    [Reactive] protected bool InternalIsPlaying { get; set; }
    [Reactive] protected bool InternalIsReady { get; set; }
    [Reactive] protected double InternalPlaybackRate { get; set; }
    [Reactive] protected string InternalStatusText { get; set; }
    [Reactive] protected double InternalVolume { get; set; }

    // --- IMediaPlayerAdapter Implementation ---
    public IObservable<TimeSpan> CurrentTime => this.WhenAnyValue(x => x.InternalCurrentTime);
    public IObservable<TimeSpan> Duration => this.WhenAnyValue(x => x.InternalDuration);
    public IObservable<bool> IsPlaying => this.WhenAnyValue(x => x.InternalIsPlaying);
    public IObservable<bool> IsReady => this.WhenAnyValue(x => x.InternalIsReady);
    public IObservable<double> PlaybackRate => this.WhenAnyValue(x => x.InternalPlaybackRate);
    public IObservable<string> PlaybackStatusText => this.WhenAnyValue(x => x.InternalStatusText);
    public IObservable<double> Volume => this.WhenAnyValue(x => x.InternalVolume);
    public virtual IObservable<bool> CanControlPlayer => IsReady;

    // Compensates for the window-level LayoutTransformControl so native video controls
    // (WebView, VideoView) are sized to their correct physical bounds at any zoom level.
    [Reactive] public double InverseUiScale { get; private set; }

    public abstract void Play();
    public abstract void Pause();
    public abstract void SeekTo(TimeSpan time);
    public abstract void SetPlaybackRate(double rate);
    public virtual void SetVolume(double volume)
    {
        InternalVolume = volume;
    }

    protected VideoPlayerViewModelBase(
        ISongDataService songDataService,
        ISettingsService settingsService,
        MediaControlsFactory mediaControlsFactory)
    {
        LoopingManager = new LoopingManager();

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
        MediaControlsViewModel = mediaControlsFactory(
            this,
            LoopingManager,
            async () =>
            {
                // This logic is now shared!
                if (Song != null)
                {
                    await songDataService.SaveSongAsync(Song, false);
                }
            }
        );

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
                LoopingManager.Items = items;
                var firstSection = LoopingManager.AllLoopSections.FirstOrDefault();
                LoopingManager.SelectedLoopSections = firstSection != null ? [firstSection] : [];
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
    }
}