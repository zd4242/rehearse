using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// Coordinates visual + audio feedback while fine-tuning loop section boundaries:
///   1. Live paused video-frame seeking while dragging a trim handle (throttled on local video).
///   2. Debounced single-pass audio audition when nudging or releasing a boundary.
///   3. Loop seam turnaround preview (plays tail leading into End, then wraps to Start).
/// </summary>
public class LoopBoundaryAudioPreviewController : IDisposable
{
    private const double _minWindowSeconds = 0.15;
    private const double _maxWindowSeconds = 1.5;
    private const double _defaultSeamHalfWindowSeconds = 0.9;
    private const int _liveScrubThrottleMs = 50;
    private const int _nudgeAuditionDebounceMs = 95;

    private readonly IMediaPlayerAdapter _player;
    private readonly LoopingManager _loopingManager;
    private readonly ISettingsService _settingsService;

    private readonly CompositeDisposable _disposables = new();
    private IDisposable? _debounceTimer;
    private IDisposable? _playbackTimer;

    private TimeSpan _lastKnownCurrentTime;
    private bool _lastKnownIsPlaying;
    private double _lastKnownPlaybackRate = 1.0;

    private bool _hasSavedPlaybackState;
    private TimeSpan _savedPosition;
    private bool _savedIsPlaying;
    private bool _isDraggingScrub;
    private long _lastLiveScrubMs;

    public LoopBoundaryAudioPreviewController(
        IMediaPlayerAdapter player,
        LoopingManager loopingManager,
        ISettingsService settingsService)
    {
        _player = player;
        _loopingManager = loopingManager;
        _settingsService = settingsService;

        _player.CurrentTime
            .Subscribe(t => _lastKnownCurrentTime = t)
            .DisposeWith(_disposables);

        _player.IsPlaying
            .Subscribe(p => _lastKnownIsPlaying = p)
            .DisposeWith(_disposables);

        _player.PlaybackRate
            .Subscribe(r => _lastKnownPlaybackRate = r)
            .DisposeWith(_disposables);
    }

    public void BeginDragScrub(LoopSection section, BoundaryEdge edge, bool avFeedbackEnabled)
    {
        if (!avFeedbackEnabled)
            return;

        CancelTimers();
        SnapshotPlaybackIfNeeded();
        _isDraggingScrub = true;
        _loopingManager.IsAudioPreviewingBoundary = true;
        _lastLiveScrubMs = 0;

        if (_lastKnownIsPlaying)
            _player.Pause();

        var edgeTime = edge == BoundaryEdge.Start ? section.StartTime : section.EndTime;
        if (edgeTime.HasValue)
            NotifyDragScrub(section, edge, edgeTime.Value, avFeedbackEnabled);
    }

    public void NotifyDragScrub(LoopSection section, BoundaryEdge edge, TimeSpan edgeTime, bool avFeedbackEnabled)
    {
        if (!avFeedbackEnabled || !_isDraggingScrub)
            return;

        UpdateWindowState(section, edge);

        if (!_player.SupportsLiveScrubSeek)
            return;

        var now = Environment.TickCount64;
        if (now - _lastLiveScrubMs < _liveScrubThrottleMs)
            return;

        _lastLiveScrubMs = now;
        _player.SeekPausedTo(edgeTime);
    }

    public void EndDragScrub(LoopSection? section, BoundaryEdge? edge, bool avFeedbackEnabled)
    {
        if (!_isDraggingScrub)
            return;

        _isDraggingScrub = false;

        if (avFeedbackEnabled && section != null && edge.HasValue && HasValidRange(section))
        {
            PlaySingleAuditionWindow(section, edge.Value);
            return;
        }

        EndAudioPreview();
    }

    public void RequestAudioPreview(LoopSection section, BoundaryEdge edge)
    {
        if (!HasValidRange(section))
            return;

        _isDraggingScrub = false;
        CancelTimers();
        SnapshotPlaybackIfNeeded();
        _loopingManager.IsAudioPreviewingBoundary = true;
        UpdateWindowState(section, edge);

        if (_player.SupportsLiveScrubSeek)
        {
            var edgeTime = edge == BoundaryEdge.Start ? section.StartTime!.Value : section.EndTime!.Value;
            _player.SeekPausedTo(edgeTime);
        }

        _debounceTimer = Observable.Timer(TimeSpan.FromMilliseconds(_nudgeAuditionDebounceMs), RxApp.MainThreadScheduler)
            .Subscribe(_ => PlaySingleAuditionWindow(section, edge));
    }

    public void RequestSeamPreview(LoopSection section)
    {
        if (!HasValidRange(section))
            return;

        _isDraggingScrub = false;
        CancelTimers();
        SnapshotPlaybackIfNeeded();
        _loopingManager.IsAudioPreviewingBoundary = true;

        var start = section.StartTime!.Value;
        var end = section.EndTime!.Value;
        var halfLen = (end - start).TotalSeconds / 2.0;
        var halfWindow = TimeSpan.FromSeconds(Math.Clamp(
            Math.Min(_defaultSeamHalfWindowSeconds, halfLen),
            0.15,
            _defaultSeamHalfWindowSeconds));

        var tailStart = end - halfWindow;
        var headEnd = start + halfWindow;

        _loopingManager.AudioPreviewEdge = BoundaryEdge.End;
        _loopingManager.AudioPreviewWindowStart = tailStart;
        _loopingManager.AudioPreviewWindowEnd = end;

        var rate = Math.Max(0.1, _lastKnownPlaybackRate);
        var tailRealDuration = TimeSpan.FromSeconds((end - tailStart).TotalSeconds / rate);

        _player.SeekTo(tailStart);
        _player.Play();

        _playbackTimer = Observable.Timer(tailRealDuration, RxApp.MainThreadScheduler)
            .Subscribe(_ =>
            {
                if (!_loopingManager.IsAudioPreviewingBoundary)
                    return;

                _loopingManager.AudioPreviewEdge = BoundaryEdge.Start;
                _loopingManager.AudioPreviewWindowStart = start;
                _loopingManager.AudioPreviewWindowEnd = headEnd;

                var headRealDuration = TimeSpan.FromSeconds((headEnd - start).TotalSeconds / Math.Max(0.1, _lastKnownPlaybackRate));
                _player.SeekTo(start);
                _player.Play();

                _playbackTimer = Observable.Timer(headRealDuration, RxApp.MainThreadScheduler)
                    .Subscribe(_ => EndAudioPreview());
            });
    }

    public void EndAudioPreviewIfActive()
    {
        if (_loopingManager.IsAudioPreviewingBoundary || _isDraggingScrub)
            EndAudioPreview();
    }

    private void PlaySingleAuditionWindow(LoopSection section, BoundaryEdge edge)
    {
        if (!HasValidRange(section))
        {
            EndAudioPreview();
            return;
        }

        var (windowStart, windowEnd) = ComputeWindow(section, edge);
        _loopingManager.AudioPreviewEdge = edge;
        _loopingManager.AudioPreviewWindowStart = windowStart;
        _loopingManager.AudioPreviewWindowEnd = windowEnd;

        var rate = Math.Max(0.1, _lastKnownPlaybackRate);
        var realDuration = TimeSpan.FromSeconds((windowEnd - windowStart).TotalSeconds / rate);

        _player.SeekTo(windowStart);
        _player.Play();

        _playbackTimer?.Dispose();
        _playbackTimer = Observable.Timer(realDuration, RxApp.MainThreadScheduler)
            .Subscribe(_ => EndAudioPreview());
    }

    private void SnapshotPlaybackIfNeeded()
    {
        if (_hasSavedPlaybackState)
            return;

        _savedPosition = _lastKnownCurrentTime;
        _savedIsPlaying = _lastKnownIsPlaying;
        _hasSavedPlaybackState = true;
    }

    private void UpdateWindowState(LoopSection section, BoundaryEdge edge)
    {
        if (!HasValidRange(section))
            return;

        var (windowStart, windowEnd) = ComputeWindow(section, edge);
        _loopingManager.AudioPreviewWindowStart = windowStart;
        _loopingManager.AudioPreviewWindowEnd = windowEnd;
        _loopingManager.AudioPreviewEdge = edge;
    }

    private (TimeSpan Start, TimeSpan End) ComputeWindow(LoopSection section, BoundaryEdge edge)
    {
        var sectionStart = section.StartTime!.Value;
        var sectionEnd = section.EndTime!.Value;
        var windowSeconds = Math.Clamp(
            _settingsService.Current.LoopBoundaryAudioPreviewSeconds,
            _minWindowSeconds,
            _maxWindowSeconds);
        var window = TimeSpan.FromSeconds(windowSeconds);

        if (edge == BoundaryEdge.Start)
        {
            var end = sectionStart + window;
            if (end > sectionEnd)
                end = sectionEnd;

            return (sectionStart, end);
        }

        var start = sectionEnd - window;
        if (start < sectionStart)
            start = sectionStart;

        return (start, sectionEnd);
    }

    private static bool HasValidRange(LoopSection section) =>
        section.StartTime.HasValue
        && section.EndTime.HasValue
        && section.EndTime.Value > section.StartTime.Value;

    private void CancelTimers()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = null;
        _playbackTimer?.Dispose();
        _playbackTimer = null;
    }

    private void EndAudioPreview()
    {
        CancelTimers();
        _isDraggingScrub = false;

        var shouldRestore = _hasSavedPlaybackState;
        var savedPos = _savedPosition;
        var savedPlaying = _savedIsPlaying;
        _hasSavedPlaybackState = false;

        _loopingManager.IsAudioPreviewingBoundary = false;
        _loopingManager.AudioPreviewEdge = null;
        _loopingManager.AudioPreviewWindowStart = null;
        _loopingManager.AudioPreviewWindowEnd = null;

        if (!shouldRestore)
            return;

        if (savedPlaying)
        {
            _player.SeekTo(savedPos);
            _player.Play();
        }
        else
        {
            _player.Pause();
        }
    }

    public void Dispose()
    {
        CancelTimers();
        _disposables.Dispose();
    }
}
