using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Formats and parses user-facing timeline timecodes (e.g. "1:12.40", "1:02:04", or "72.4").
/// </summary>
public static class TimecodeParser
{
    public static string FormatCompact(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
            t = TimeSpan.Zero;

        var totalHours = (int)t.TotalHours;
        if (totalHours > 0)
            return $"{totalHours}:{t.Minutes:D2}:{t.Seconds:D2}";

        return $"{t.Minutes}:{t.Seconds:D2}";
    }

    public static string FormatPrecise(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
            t = TimeSpan.Zero;

        var cs = (int)Math.Round(t.Milliseconds / 10.0, MidpointRounding.AwayFromZero);
        if (cs >= 100)
        {
            t = t.Add(TimeSpan.FromMilliseconds(1000 - t.Milliseconds));
            cs = 0;
        }

        var totalHours = (int)t.TotalHours;
        if (totalHours > 0)
            return $"{totalHours}:{t.Minutes:D2}:{t.Seconds:D2}.{cs:D2}";

        return $"{t.Minutes}:{t.Seconds:D2}.{cs:D2}";
    }

    public static bool TryParse(string? input, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var trimmed = input.Trim();
        var parts = trimmed.Split(':');

        if (parts.Length == 1)
        {
            if (!double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                || seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                return false;
            }

            result = TimeSpan.FromSeconds(seconds);
            return true;
        }

        if (parts.Length == 2)
        {
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
                return false;

            if (!double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                || seconds < 0 || seconds >= 60 || double.IsNaN(seconds))
            {
                return false;
            }

            result = TimeSpan.FromSeconds(minutes * 60.0 + seconds);
            return true;
        }

        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours))
                return false;

            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                || minutes >= 60)
            {
                return false;
            }

            if (!double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                || seconds < 0 || seconds >= 60 || double.IsNaN(seconds))
            {
                return false;
            }

            result = TimeSpan.FromSeconds(hours * 3600.0 + minutes * 60.0 + seconds);
            return true;
        }

        return false;
    }
}
