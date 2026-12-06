using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Rehearse.Features.Settings.Storage;

/// <summary>
/// Renders a proportional multi-segment horizontal bar visualizing storage usage by category.
/// </summary>
public class StorageFootprintBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<StorageSegmentViewModel>?> SegmentsProperty =
        AvaloniaProperty.Register<StorageFootprintBar, IReadOnlyList<StorageSegmentViewModel>?>(nameof(Segments));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<StorageFootprintBar, IBrush?>(nameof(TrackBrush));

    static StorageFootprintBar()
    {
        AffectsRender<StorageFootprintBar>(SegmentsProperty, TrackBrushProperty);
    }

    public IReadOnlyList<StorageSegmentViewModel>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        var radius = Math.Min(rect.Height / 2.0, 5.0);
        var rounded = new RoundedRect(rect, radius);

        using (context.PushClip(rounded))
        {
            if (TrackBrush != null)
                context.FillRectangle(TrackBrush, rect);

            var segments = Segments?.Where(s => s.Bytes > 0).ToList();
            if (segments == null || segments.Count == 0)
                return;

            const double gap = 2.0;
            var totalGaps = Math.Max(0, segments.Count - 1) * gap;
            var usableWidth = Math.Max(0, rect.Width - totalGaps);
            if (usableWidth <= 0)
                return;

            double x = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                var width = i == segments.Count - 1
                    ? Math.Max(0, rect.Width - x)
                    : Math.Max(3.0, segment.Ratio * usableWidth);

                if (x + width > rect.Width)
                    width = Math.Max(0, rect.Width - x);

                if (width > 0)
                    context.FillRectangle(segment.Brush, new Rect(x, 0, width, rect.Height));

                x += width + gap;
                if (x >= rect.Width)
                    break;
            }
        }
    }
}
