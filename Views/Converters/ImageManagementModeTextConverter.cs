using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace SongLibrary.Views.Converters;

public class ImageManagementModeTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool isManaging && isManaging ? "Exit Management Mode" : "Manage Images";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}