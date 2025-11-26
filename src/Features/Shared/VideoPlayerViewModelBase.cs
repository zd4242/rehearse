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
    protected readonly ISongDataService SongDataService;

    [Reactive] public Song? Song { get; set; }
    [Reactive] public TMedia? Media { get; set; }
    [Reactive] public MediaControlsViewModel MediaControlsViewModel { get; private set; }
    
    public LoopingManager LoopingManager { get; }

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
        MediaControlsFactory mediaControlsFactory)
    {
        SongDataService = songDataService;
        LoopingManager = new LoopingManager();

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
                    await SongDataService.SaveSongAsync(Song, false);
                }
            }
        );

        // 2. Common Logic: Sync Loop Sections when Media changes
        this.WhenAnyValue(x => x.Media)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(media =>
            {
                if (media != null)
                {
                    LoopingManager.LoopSections = media.LoopSections;
                    LoopingManager.SelectedLoopSections = (media.LoopSections.Count > 0)
                        ? [media.LoopSections.First()]
                        : [];
                }
                else
                {
                    LoopingManager.LoopSections = [];
                    LoopingManager.SelectedLoopSections = [];
                }
            })
            .DisposeWith(Disposables);
    }
}