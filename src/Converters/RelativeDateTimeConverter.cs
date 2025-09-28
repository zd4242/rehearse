using System.Globalization;
using Avalonia.Data.Converters;

namespace SongLibrary.Features.ViewConverters;

public class RelativeDateTimeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime dateTimeValue || dateTimeValue == default)
            return "Never";

        var now = DateTime.Now;
        var span = now - dateTimeValue;

        // Check if the date is today
        if (dateTimeValue.Date == now.Date)
        {
            if (span.TotalSeconds < 60)
                return "Just now";
            else if (span.TotalMinutes < 60)
                return $"{(int)span.TotalMinutes} min ago";

            // If it's today and more than an hour ago, show hours
            return $"{(int)span.TotalHours}h ago";
        }

        // Check if the date was yesterday
        else if (dateTimeValue.Date == now.Date.AddDays(-1))
        {
            return "Yesterday";
        }

        // For older dates
        else if (dateTimeValue.Year == now.Year)
        {
            return dateTimeValue.ToString("MMM d", culture); // e.g., "Jan 15"
        }
        else
        {
            return dateTimeValue.ToString("MMM d, yyyy", culture); // e.g., "Dec 20, 2022"
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // This converter is one-way
        throw new NotImplementedException();
    }
}