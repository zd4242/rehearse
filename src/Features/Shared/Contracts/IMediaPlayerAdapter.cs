namespace Rehearse.Features.Shared.Contracts;

/// <summary>
/// A player as seen by the media controls. Implementations marshal native player callbacks so
/// that every observable here emits on the UI thread.
/// </summary>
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
    bool SupportsFinePlaybackRate { get; }
    bool SupportsLiveScrubSeek { get; }
    bool UsesLinearVolumeSlider { get; } // False if the slider needs a square-law curve to feel natural
    double MaxVolume { get; }
    double MaxPlaybackRate { get; }

    void Play();
    void Pause();
    void SeekTo(TimeSpan time);
    void SeekPausedTo(TimeSpan time);
    void SetPlaybackRate(double rate);
    void SetVolume(double volume); // 0 to 100
}