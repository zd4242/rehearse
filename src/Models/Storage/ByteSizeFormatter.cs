using System.Globalization;

namespace Rehearse.Models.Storage;

public static class ByteSizeFormatter
{
    private const double Kilobyte = 1024.0;
    private const double Megabyte = 1024.0 * 1024.0;
    private const double Gigabyte = 1024.0 * 1024.0 * 1024.0;

    public static string Format(long bytes)
    {
        if (bytes <= 0)
            return "0 B";

        if (bytes < 1024)
            return $"{bytes} B";

        if (bytes < Megabyte)
            return $"{(bytes / Kilobyte).ToString("0.0", CultureInfo.InvariantCulture)} KB";

        if (bytes < Gigabyte)
            return $"{(bytes / Megabyte).ToString("0.0", CultureInfo.InvariantCulture)} MB";

        return $"{(bytes / Gigabyte).ToString("0.00", CultureInfo.InvariantCulture)} GB";
    }

    public static string FormatDelta(long bytesDifference)
    {
        if (bytesDifference == 0)
            return "0 B";

        var prefix = bytesDifference > 0 ? "-" : "+";
        return $"{prefix}{Format(Math.Abs(bytesDifference))}";
    }
}
