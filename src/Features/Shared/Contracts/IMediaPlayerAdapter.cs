namespace Rehearse.Features.Shared.Contracts;

public interface IMediaPlayerAdapter
{
    IObservable<TimeSpan> CurrentTime { get; }
    IObservable<TimeSpan> Duration { get; }
    IObservable<bool> IsPlaying { get; }
    IObservable<bool> IsReady { get; }
    IObservable<double> PlaybackRate { get; }
    IObservable<string> PlaybackStatusText { get; }  // e.g. "Buffering", "Playing", "0.5x"
    IObservable<bool> CanControlPlayer { get; } 
    IObservable<double> Volume { get; } 
    
    // IObservable<VideoPlayerDisplayState> CurrentState { get; }

    void Play();
    void Pause();
    void SeekTo(TimeSpan time);
    void SetPlaybackRate(double rate);
    void SetVolume(double volume); // 0 to 100
}