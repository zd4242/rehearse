using System.Globalization;
using Avalonia.Data.Converters;
using SongLibrary.Enums;

namespace SongLibrary.Features.ViewConverters;

public class ViewTypeToIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is SongViewType viewType)
        {
            return viewType switch
            {
                SongViewType.Grid => "M3,3H11V11H3V3M3,13H11V21H3V13M13,3H21V11H13V3M13,13H21V21H13V13Z", // Grid icon
                SongViewType.Details => "M3,4H21V8H3V4M3,10H21V14H3V10M3,16H21V20H3V16Z", // List icon
                _ => null
            };
        }
        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}