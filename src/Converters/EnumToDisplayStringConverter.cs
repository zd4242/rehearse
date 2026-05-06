using System.Globalization;
using Avalonia.Data.Converters;
using Rehearse.Enums;

namespace Rehearse.Converters;

public class EnumToDisplayStringConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            SongSortOption.LastPracticed => "Last Practiced",
            SongSortOption.Title => "Title",
            SongSortOption.Artist => "Artist",
            SongViewType.Grid => "Grid",
            SongViewType.Details => "Details",
            AppTheme.Dark => "Dark",
            AppTheme.Light => "Light",
            VideoPlayerType.YouTube => "YouTube",
            VideoPlayerType.Local => "Local",
            _ => value?.ToString()
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
