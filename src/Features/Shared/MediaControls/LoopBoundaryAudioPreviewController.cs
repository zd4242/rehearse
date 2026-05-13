using ReactiveUI;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// Drives a short looped audio "preview" at a loop section's start or end boundary while
/// the user is fine-tuning that boundary (scroll wheel or marker drag), so they can hear
/// the note the loop is landing on.
///
/// Design:
///   - Iteration model: each "iteration" plays the current window exactly once. An adjustment
///     never interrupts an in-flight iteration — instead it updates the window state and
///     resets a counter. The next iteration reads the latest window. This eliminates the
///     rapid-seek behaviour that caused YT buffering choppiness and LibVLC reentrancy
///     freezes in the previous design.
///   - Counter: each adjustment guarantees N iterations of the latest window will play AFTER
///     the adjustment, before the preview ends and prior playback state is restored.
///   - Threading: every player interaction is scheduled on RxApp.MainThreadScheduler so we
///     never call SeekTo / Play / Pause from LibVLC's own event thread.
/// </summary>
public class LoopBoundaryAudioPreviewController : IDisposable
{
    private const int _iterationsAfterLastAdjustment = 3;
    private const double _minWindowSeconds = 0.05;
    private const double _maxWindowSeconds = 1.0;

    private readonly IMediaPlayerAdapter _player;
    private readonly LoopingManager _loopingManager;
    private readonly ISettingsService _settingsService;

    private readonly CompositeDisposable _disposables = new();
    private IDisposable? _iterationTimer;

    private TimeSpan _lastKnownCurrentTime;
    private bool _lastKnownIsPlaying;
    private double _lastKnownPlaybackRate = 1.0;

    private LoopSection? _activeSection;
    private BoundaryEdge? _activeEdge;
    private TimeSpan _savedPosition;
    private bool _savedIsPlaying;

    private int _remainingIterations;
    private bool _isIterationInFlight;

    public LoopBoundaryAudioPreviewController(
        IMediaPlayerAdapter player,
        LoopingManager loopingManager,
        ISettingsService settingsService)
    {
        _player = player;
        _loopingManager = loopingManager;
        _settingsService = settingsService;

        // Cache latest player state on the main thread so we snapshot it synchronously on
        // preview entry without hitting LibVLC's event thread.
        _player.CurrentTime
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(t => _lastKnownCurrentTime = t)
            .DisposeWith(_disposables);

        _player.IsPlaying
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(p => _lastKnownIsPlaying = p)
            .DisposeWith(_disposables);

        _player.PlaybackRate
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(r => _lastKnownPlaybackRate = r)
            .DisposeWith(_disposables);
    }

    public void RequestAudioPreview(LoopSection section, BoundaryEdge edge)
    {
        if (!section.StartTime.HasValue || !section.EndTime.HasValue)
            return;
        if (section.StartTime.Value >= section.EndTime.Value)
            return;

        _activeSection = section;
        _activeEdge = edge;

        UpdateWindowState(section, edge);

        if (!_loopingManager.IsAudioPreviewingBoundary)
        {
            _savedPosition = _lastKnownCurrentTime;
            _savedIsPlaying = _lastKnownIsPlaying;
            _loopingManager.IsAudioPreviewingBoundary = true;
            _remainingIterations = _iterationsAfterLastAdjustment;
            StartIteration();
        }
        else
        {
            // Reset the counter so we always get N iterations of the LATEST window after
            // this adjustment. If an iteration is currently in flight it's playing the
            // previous window — reserve an extra slot so it doesn't "count" toward the N.
            _remainingIterations = _iterationsAfterLastAdjustment + (_isIterationInFlight ? 1 : 0);
        }
    }

    public void EndAudioPreviewIfActive()
    {
        if (_loopingManager.IsAudioPreviewingBoundary)
            EndAudioPreview();
    }

    private void UpdateWindowState(LoopSection section, BoundaryEdge edge)
    {
        var (windowStart, windowEnd) = ComputeWindow(section, edge);
        _loopingManager.AudioPreviewWindowStart = windowStart;
        _loopingManager.AudioPreviewWindowEnd = windowEnd;
        _loopingManager.AudioPreviewEdge = edge;
    }

    private void StartIteration()
    {
        if (_activeSection == null || _activeEdge == null
            || !_activeSection.StartTime.HasValue || !_activeSection.EndTime.HasValue
            || _activeSection.StartTime.Value >= _activeSection.EndTime.Value)
        {
            EndAudioPreview();
            return;
        }

        // Re-read the window at the start of each iteration so we always play the LATEST
        // boundary the user has scrolled/dragged to.
        var (windowStart, windowEnd) = ComputeWindow(_activeSection, _activeEdge.Value);
        _loopingManager.AudioPreviewWindowStart = windowStart;
        _loopingManager.AudioPreviewWindowEnd = windowEnd;

        var rate = Math.Max(0.1, _lastKnownPlaybackRate);
        var realDuration = TimeSpan.FromSeconds((windowEnd - windowStart).TotalSeconds / rate);

        _isIterationInFlight = true;
        _player.SeekTo(windowStart);
        _player.Play();

        _iterationTimer?.Dispose();
        _iterationTimer = Observable.Timer(realDuration, RxApp.MainThreadScheduler)
            .Subscribe(_ => OnIterationComplete());
    }

    private void OnIterationComplete()
    {
        _isIterationInFlight = false;
        _remainingIterations--;

        if (_remainingIterations > 0 && _loopingManager.IsAudioPreviewingBoundary)
            StartIteration();
        else
            EndAudioPreview();
    }

    private (TimeSpan start, TimeSpan end) ComputeWindow(LoopSection section, BoundaryEdge edge)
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
            if (end > sectionEnd) end = sectionEnd;
            return (sectionStart, end);
        }
        else
        {
            var start = sectionEnd - window;
            if (start < sectionStart) start = sectionStart;
            return (start, sectionEnd);
        }
    }

    private void EndAudioPreview()
    {
        _iterationTimer?.Dispose();
        _iterationTimer = null;
        _isIterationInFlight = false;
        _remainingIterations = 0;
        _activeSection = null;
        _activeEdge = null;

        _loopingManager.IsAudioPreviewingBoundary = false;
        _loopingManager.AudioPreviewEdge = null;
        _loopingManager.AudioPreviewWindowStart = null;
        _loopingManager.AudioPreviewWindowEnd = null;

        _player.SeekTo(_savedPosition);
        if (_savedIsPlaying)
            _player.Play();
        else
            _player.Pause();
    }

    public void Dispose()
    {
        _iterationTimer?.Dispose();
        _disposables.Dispose();
    }
}
