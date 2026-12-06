using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

public readonly record struct TimelineRulerTick(
    double Seconds,
    bool IsMajor,
    string? Label);

/// <summary>
/// Computes human-readable major and minor time ruler ticks for any visible timeline span and width.
/// </summary>
public static class TimelineRulerTicks
{
    private static readonly double[] _majorStepsSeconds =
    [
        0.1, 0.25, 0.5,
        1.0, 2.0, 5.0, 10.0, 15.0, 30.0,
        60.0, 120.0, 300.0, 600.0, 1200.0, 1800.0, 3600.0
    ];

    public static (double MajorStepSeconds, int MinorSubdivisions) ChooseStep(
        double visibleSpanSeconds,
        double trackWidthPx,
        double targetMajorSpacingPx = 88.0)
    {
        if (visibleSpanSeconds <= 0 || trackWidthPx <= 1.0)
            return (10.0, 5);

        var minSecondsPerLabel = (targetMajorSpacingPx / trackWidthPx) * visibleSpanSeconds;
        double major = _majorStepsSeconds[^1];

        for (int i = 0; i < _majorStepsSeconds.Length; i++)
        {
            if (_majorStepsSeconds[i] >= minSecondsPerLabel)
            {
                major = _majorStepsSeconds[i];
                break;
            }
        }

        int subdivisions = major switch
        {
            <= 0.25 => 5,
            0.5 => 5,
            1.0 => 4,
            2.0 => 4,
            5.0 => 5,
            10.0 => 5,
            15.0 => 3,
            30.0 => 6,
            60.0 => 4,
            120.0 => 4,
            300.0 => 5,
            _ => 4
        };

        return (major, subdivisions);
    }

    public static List<TimelineRulerTick> ComputeTicks(
        double viewStartSeconds,
        double viewSpanSeconds,
        double durationSeconds,
        double trackWidthPx,
        double targetMajorSpacingPx = 88.0)
    {
        var result = new List<TimelineRulerTick>();
        if (durationSeconds <= 0 || viewSpanSeconds <= 0 || trackWidthPx <= 1.0)
            return result;

        var (majorStep, subdivisions) = ChooseStep(viewSpanSeconds, trackWidthPx, targetMajorSpacingPx);
        var minorStep = majorStep / subdivisions;
        var viewEnd = Math.Min(durationSeconds, viewStartSeconds + viewSpanSeconds);

        var firstMinorIndex = (long)Math.Ceiling((viewStartSeconds - 1e-6) / minorStep);
        if (firstMinorIndex < 0)
            firstMinorIndex = 0;

        var lastMinorIndex = (long)Math.Floor((viewEnd + 1e-6) / minorStep);

        for (long idx = firstMinorIndex; idx <= lastMinorIndex; idx++)
        {
            var sec = idx * minorStep;
            if (sec > durationSeconds + 1e-6)
                break;

            var isMajor = idx % subdivisions == 0;
            var label = isMajor ? FormatTickLabel(sec, majorStep) : null;
            result.Add(new TimelineRulerTick(sec, isMajor, label));
        }

        return result;
    }

    public static string FormatTickLabel(double seconds, double majorStepSeconds)
    {
        if (seconds < 0)
            seconds = 0;

        var ts = TimeSpan.FromSeconds(seconds);
        if (majorStepSeconds < 1.0)
        {
            var whole = TimecodeParser.FormatCompact(TimeSpan.FromSeconds(Math.Floor(seconds)));
            var frac = seconds - Math.Floor(seconds);
            var decimals = majorStepSeconds < 0.25 ? "00" : "0";
            var fracDigits = Math.Round(frac * (decimals.Length == 2 ? 100 : 10))
                .ToString(decimals, CultureInfo.InvariantCulture);
            return $"{whole}.{fracDigits}";
        }

        return TimecodeParser.FormatCompact(ts);
    }
}
