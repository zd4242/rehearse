using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Renders a single tile from a storyboard sprite sheet directly via DrawingContext without
/// allocating intermediate CroppedBitmap instances on mouse move.
/// </summary>
public sealed class StoryboardFrameView : Control
{
    public static readonly StyledProperty<Bitmap?> SheetProperty =
        AvaloniaProperty.Register<StoryboardFrameView, Bitmap?>(nameof(Sheet));

    public static readonly StyledProperty<PixelRect> SourceRectProperty =
        AvaloniaProperty.Register<StoryboardFrameView, PixelRect>(nameof(SourceRect));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<StoryboardFrameView, double>(nameof(CornerRadius), 5.0);

    public Bitmap? Sheet
    {
        get => GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    public PixelRect SourceRect
    {
        get => GetValue(SourceRectProperty);
        set => SetValue(SourceRectProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    static StoryboardFrameView()
    {
        AffectsRender<StoryboardFrameView>(SheetProperty, SourceRectProperty, CornerRadiusProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<StoryboardFrameView>(false);
    }

    public override void Render(DrawingContext ctx)
    {
        var sheet = Sheet;
        var src = SourceRect;
        var bounds = new Rect(Bounds.Size);
        if (sheet == null || src.Width <= 0 || src.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var srcRect = new Rect(src.X, src.Y, src.Width, src.Height);
        using (ctx.PushClip(new RoundedRect(bounds, CornerRadius)))
        {
            ctx.DrawImage(sheet, srcRect, bounds);
        }
    }
}
