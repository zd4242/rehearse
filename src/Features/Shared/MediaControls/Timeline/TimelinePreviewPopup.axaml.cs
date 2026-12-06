using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Rehearse.Models;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Floating OS-level popup preview card anchored to VideoTimelineControl. Because Popup creates
/// a top-level Win32 HWND, it renders cleanly above native Chromium WebView and LibVLC VideoView
/// surfaces without airspace clipping.
/// </summary>
public partial class TimelinePreviewPopup : UserControl
{
    private const double _targetThumbWidth = 176.0;
    private const double _fixedThumbCardWidth = _targetThumbWidth + 14.0;
    private const double _minThumbHeight = 64.0;
    private const double _maxThumbHeight = 132.0;

    private Control? _placementTarget;
    private VideoStoryboard? _storyboard;
    private TimelineHoverPreviewState? _lastState;
    private Window? _hostWindow;

    public TimelinePreviewPopup()
    {
        InitializeComponent();
    }

    public void AttachTo(Control placementTarget)
    {
        _placementTarget = placementTarget;
        PreviewPopup.PlacementTarget = placementTarget;
    }

    public void SetStoryboard(VideoStoryboard? storyboard)
    {
        if (ReferenceEquals(_storyboard, storyboard))
            return;

        if (_storyboard != null)
            _storyboard.SheetLoaded -= OnStoryboardSheetLoaded;

        _storyboard = storyboard;

        if (_storyboard != null)
            _storyboard.SheetLoaded += OnStoryboardSheetLoaded;

        if (_lastState != null && PreviewPopup.IsOpen)
            ApplyFrame(_lastState.Time);
    }

    public void Update(TimelineHoverPreviewState? state)
    {
        _lastState = state;
        if (state == null || _placementTarget == null)
        {
            Hide();
            return;
        }

        EnsureHostWindowHook();

        if (state.IsBoundaryDrag && state.DragEdge.HasValue)
        {
            DragPrefixText.Text = state.DragEdge.Value == BoundaryEdge.Start ? "Start" : "End";
            DragPrefixText.IsVisible = true;
        }
        else if (state.IsBoundaryDrag)
        {
            DragPrefixText.Text = "Move";
            DragPrefixText.IsVisible = true;
        }
        else
        {
            DragPrefixText.IsVisible = false;
        }

        TimestampText.Text = state.ShowPreciseTime
            ? TimecodeParser.FormatPrecise(state.Time)
            : TimecodeParser.FormatCompact(state.Time);

        if (state.HoveredGroup is { } hoveredGroup)
        {
            PrimarySectionDot.Fill = new SolidColorBrush(hoveredGroup.BaseColor);
            PrimarySectionName.Text = string.IsNullOrWhiteSpace(hoveredGroup.Name) ? "Group" : hoveredGroup.Name;
            SectionBadge.IsVisible = true;
            OverlapCountText.Text = $"({hoveredGroup.Sections.Count})";
            OverlapCountText.IsVisible = true;
        }
        else if (state.IsBoundaryDrag && state.ActiveLoopDuration.HasValue)
        {
            if (state.PrimarySection is { } dragged)
            {
                PrimarySectionDot.Fill = new SolidColorBrush(dragged.SectionColor);
                PrimarySectionName.Text = $"{state.ActiveLoopDuration.Value.TotalSeconds:0.00}s";
                SectionBadge.IsVisible = true;
                OverlapCountText.IsVisible = false;
            }
            else
            {
                SectionBadge.IsVisible = false;
                OverlapCountText.IsVisible = false;
            }
        }
        else if (state.PrimarySection is { } primary)
        {
            PrimarySectionDot.Fill = new SolidColorBrush(primary.SectionColor);
            var sectionLabel = string.IsNullOrWhiteSpace(primary.Name) ? "Loop Section" : primary.Name;
            if (primary.Group is { } parentGroup && !string.IsNullOrWhiteSpace(parentGroup.Name))
                sectionLabel = $"{parentGroup.Name} › {sectionLabel}";

            PrimarySectionName.Text = sectionLabel;
            SectionBadge.IsVisible = true;

            var extraCount = state.OverlappingSections.Count(s => !ReferenceEquals(s, primary));
            if (extraCount > 0)
            {
                OverlapCountText.Text = $"+{extraCount}";
                OverlapCountText.IsVisible = true;
            }
            else
            {
                OverlapCountText.IsVisible = false;
            }
        }
        else
        {
            SectionBadge.IsVisible = false;
            OverlapCountText.IsVisible = false;
        }

        ApplyFrame(state.Time);
        UpdatePopupOffset(state);

        if (!PreviewPopup.IsOpen)
            PreviewPopup.IsOpen = true;
    }

    public void Hide()
    {
        _lastState = null;
        if (PreviewPopup.IsOpen)
            PreviewPopup.IsOpen = false;
    }

    private void ApplyFrame(TimeSpan time)
    {
        if (_storyboard != null
            && _storyboard.TryGetFrame(time, out var sheet, out var srcRect, out _)
            && sheet != null)
        {
            var aspect = _storyboard.TileWidth > 0
                ? (double)_storyboard.TileHeight / _storyboard.TileWidth
                : 9.0 / 16.0;
            FrameView.Width = _targetThumbWidth;
            FrameView.Height = Math.Clamp(Math.Round(_targetThumbWidth * aspect), _minThumbHeight, _maxThumbHeight);
            FrameView.Sheet = sheet;
            FrameView.SourceRect = srcRect;
            ThumbnailContainer.IsVisible = true;
            CardBorder.Width = _fixedThumbCardWidth;
        }
        else
        {
            FrameView.Sheet = null;
            ThumbnailContainer.IsVisible = false;
            CardBorder.Width = double.NaN;
        }
    }

    private void UpdatePopupOffset(TimelineHoverPreviewState state)
    {
        if (_placementTarget == null)
            return;

        double cardWidth;
        if (ThumbnailContainer.IsVisible)
        {
            cardWidth = _fixedThumbCardWidth;
        }
        else
        {
            CardBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            cardWidth = CardBorder.DesiredSize.Width > 0 ? CardBorder.DesiredSize.Width : 96;
        }

        // PlacementTarget sits inside MainWindow's LayoutTransformControl (UiScale), whereas
        // Popup offsets operate in TopLevel DIPs, so scale local X coordinates accordingly.
        var scale = 1.0;
        if (TopLevel.GetTopLevel(_placementTarget) is { } topLevel
            && _placementTarget.TransformToVisual(topLevel) is { } matrix
            && matrix.M11 > 0.1)
        {
            scale = matrix.M11;
        }

        var scaledAnchorX = state.AnchorX * scale;
        var minLeft = state.TrackPadX * scale;
        var maxLeft = Math.Max(minLeft, (state.ControlWidth - state.TrackPadX) * scale - cardWidth);
        var targetLeft = Math.Clamp(scaledAnchorX - cardWidth / 2.0, minLeft, maxLeft);

        PreviewPopup.HorizontalOffset = targetLeft;
        PreviewPopup.VerticalOffset = -4.0;
    }

    private void OnStoryboardSheetLoaded(object? sender, int sheetIndex)
    {
        if (_lastState != null && PreviewPopup.IsOpen)
        {
            ApplyFrame(_lastState.Time);
            UpdatePopupOffset(_lastState);
        }
    }

    private void EnsureHostWindowHook()
    {
        if (_hostWindow != null || _placementTarget == null)
            return;

        if (TopLevel.GetTopLevel(_placementTarget) is Window window)
        {
            _hostWindow = window;
            _hostWindow.Deactivated += OnHostWindowDeactivated;
        }
    }

    private void OnHostWindowDeactivated(object? sender, EventArgs e) => Hide();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Hide();

        if (_hostWindow != null)
        {
            _hostWindow.Deactivated -= OnHostWindowDeactivated;
            _hostWindow = null;
        }

        if (_storyboard != null)
            _storyboard.SheetLoaded -= OnStoryboardSheetLoaded;
    }
}
