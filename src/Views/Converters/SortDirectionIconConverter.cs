using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace SongLibrary.Views.Converters;

public class SortDirectionIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool isDescending && !isDescending)
        {
            return "M7,15L12,10L17,15H7Z"; // Up arrow
        }
        return "M7,10L12,15L17,10H7Z"; // down arrow
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}