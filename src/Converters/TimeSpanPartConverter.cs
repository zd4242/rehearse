using System.Globalization;
using Avalonia.Data.Converters;

namespace Rehearse.Converters;

public class TimeSpanPartConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not TimeSpan ts || parameter is not string part)
        {
            return string.Empty;
        }

        return part switch
        {
            "Minutes" => ts.TotalSeconds >= 60 ? ts.ToString("m\\:") : string.Empty,
            "Seconds" => ts.TotalSeconds >= 60 ? ts.ToString("ss") : ((int)ts.TotalSeconds).ToString(),
            "Fraction" => (ts.Milliseconds / 10).ToString("D2"),
            _ => string.Empty
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
