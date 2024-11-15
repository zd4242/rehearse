using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SongLibrary.Enums;

namespace SongLibrary.Views.Converters;

public class SortOptionDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is SongSortOption sortOption)
        {
            return sortOption switch
            {
                SongSortOption.LastPracticed => "Last Practiced",
                SongSortOption.Title => "Title",
                SongSortOption.Artist => "Artist",
                _ => sortOption.ToString()
            };
        }
        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}