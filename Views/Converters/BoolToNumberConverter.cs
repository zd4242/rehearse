using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace SongLibrary.Views.Converters;

public class BoolToNumberConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool isVisible && parameter is string width)
        {
            return isVisible ? double.Parse(width) : 0;
        }
        return 0;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}