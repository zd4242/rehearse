using System.Globalization;
using Avalonia.Data.Converters;

namespace Rehearse.Converters;

public class PracticeRecencyOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime dt || dt == default) return 0.3;
        return (DateTime.Now - dt).TotalDays switch
        {
            < 7  => 0.65,
            < 30 => 0.45,
            _    => 0.3
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
