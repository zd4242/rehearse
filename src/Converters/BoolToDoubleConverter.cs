using System.Globalization;
using Avalonia.Data.Converters;

namespace Rehearse.Converters;

public class BoolToDoubleConverter : IValueConverter
{
    private const double _trueValue  = 1.0;
    private const double _falseValue  = 0.0;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool b)
        {
            return b ? _trueValue : _falseValue;
        }

        return AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}