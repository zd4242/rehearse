using Rehearse.Models;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Frame-rate-independent exponential animation state for smooth YouTube-like timeline motion.
/// Stops ticking automatically once every channel settles to its target.
/// </summary>
public sealed class TimelineAnimationState
{
    private const double _settleEpsilon = 0.002;
    private const double _trackHoverTau = 0.045;
    private const double _previewAlphaTau = 0.04;
    private const double _sectionHoverTau = 0.045;
    private const double _handleHoverTau = 0.04;
    private const double _overviewRevealTau = 0.055;
    private const double _normalGlowDurationSec = 0.16;
    private const double _downbeatGlowDurationSec = 0.24;

    private readonly Dictionary<LoopSection, double> _sectionHover = new();
    private readonly List<LoopSection> _pruneBuffer = [];

    public double TrackHoverT { get; private set; }
    public double HoverPreviewAlpha { get; private set; }
    public double StartHandleHoverT { get; private set; }
    public double EndHandleHoverT { get; private set; }
    public double OverviewRevealT { get; private set; }
    public double GlowIntensity { get; private set; }
    public bool IsDownbeatGlow { get; private set; }

    public double TrackHoverTarget { get; set; }
    public double HoverPreviewTarget { get; set; }
    public double StartHandleHoverTarget { get; set; }
    public double EndHandleHoverTarget { get; set; }
    public double OverviewRevealTarget { get; set; }

    private readonly HashSet<LoopSection> _hoveredSectionTargets = [];
    private double _glowElapsedSec;
    private double _glowDurationSec = _normalGlowDurationSec;

    public bool HasActiveAnimations { get; private set; }

    public void SetHoveredSections(IEnumerable<LoopSection>? sections)
    {
        _hoveredSectionTargets.Clear();
        if (sections == null)
            return;

        foreach (var s in sections)
        {
            _hoveredSectionTargets.Add(s);
            _sectionHover.TryAdd(s, 0.0);
        }
    }

    public double GetSectionHoverT(LoopSection section) =>
        _sectionHover.TryGetValue(section, out var v) ? v : 0.0;

    public void TriggerGlow(bool isDownbeat)
    {
        GlowIntensity = 1.0;
        IsDownbeatGlow = isDownbeat;
        _glowElapsedSec = 0.0;
        _glowDurationSec = isDownbeat ? _downbeatGlowDurationSec : _normalGlowDurationSec;
        HasActiveAnimations = true;
    }

    public void SnapOverviewReveal(bool visible)
    {
        var v = visible ? 1.0 : 0.0;
        OverviewRevealTarget = v;
        OverviewRevealT = v;
    }

    public bool NeedsTick()
    {
        if (GlowIntensity > 0)
            return true;

        if (Math.Abs(TrackHoverTarget - TrackHoverT) > _settleEpsilon)
            return true;

        if (Math.Abs(HoverPreviewTarget - HoverPreviewAlpha) > _settleEpsilon)
            return true;

        if (Math.Abs(StartHandleHoverTarget - StartHandleHoverT) > _settleEpsilon)
            return true;

        if (Math.Abs(EndHandleHoverTarget - EndHandleHoverT) > _settleEpsilon)
            return true;

        if (Math.Abs(OverviewRevealTarget - OverviewRevealT) > _settleEpsilon)
            return true;

        foreach (var (section, value) in _sectionHover)
        {
            var target = _hoveredSectionTargets.Contains(section) ? 1.0 : 0.0;
            if (Math.Abs(target - value) > _settleEpsilon)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Advances all animation channels by <paramref name="dtSeconds"/>. Returns true while any
    /// channel is still moving.
    /// </summary>
    public bool Tick(double dtSeconds)
    {
        dtSeconds = Math.Clamp(dtSeconds, 0.0, 0.1);
        bool moving = false;

        TrackHoverT = StepExponential(TrackHoverT, TrackHoverTarget, dtSeconds, _trackHoverTau, ref moving);
        HoverPreviewAlpha = StepExponential(HoverPreviewAlpha, HoverPreviewTarget, dtSeconds, _previewAlphaTau, ref moving);
        StartHandleHoverT = StepExponential(StartHandleHoverT, StartHandleHoverTarget, dtSeconds, _handleHoverTau, ref moving);
        EndHandleHoverT = StepExponential(EndHandleHoverT, EndHandleHoverTarget, dtSeconds, _handleHoverTau, ref moving);
        OverviewRevealT = StepExponential(OverviewRevealT, OverviewRevealTarget, dtSeconds, _overviewRevealTau, ref moving);

        if (_sectionHover.Count > 0)
        {
            _pruneBuffer.Clear();
            foreach (var section in _sectionHover.Keys.ToList())
            {
                var current = _sectionHover[section];
                var target = _hoveredSectionTargets.Contains(section) ? 1.0 : 0.0;
                var next = StepExponential(current, target, dtSeconds, _sectionHoverTau, ref moving);
                if (next <= 0.0 && target <= 0.0)
                    _pruneBuffer.Add(section);
                else
                    _sectionHover[section] = next;
            }

            for (int i = 0; i < _pruneBuffer.Count; i++)
                _sectionHover.Remove(_pruneBuffer[i]);
        }

        if (GlowIntensity > 0)
        {
            _glowElapsedSec += dtSeconds;
            GlowIntensity = Math.Max(0.0, 1.0 - _glowElapsedSec / _glowDurationSec);
            if (GlowIntensity > 0)
                moving = true;
        }

        HasActiveAnimations = moving;
        return moving;
    }

    private static double StepExponential(double current, double target, double dt, double tau, ref bool moving)
    {
        var diff = target - current;
        if (Math.Abs(diff) <= _settleEpsilon)
            return target;

        var alpha = 1.0 - Math.Exp(-dt / tau);
        var next = current + diff * alpha;
        if (Math.Abs(target - next) <= _settleEpsilon)
            return target;

        moving = true;
        return next;
    }
}
