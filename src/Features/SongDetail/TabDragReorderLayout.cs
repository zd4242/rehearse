namespace Rehearse.Features.SongDetail;

/// <summary>
/// Pure geometry and slot-swapping math for Chromium-style horizontal tab drag reordering.
/// Operates over the contiguous draggable slice of tabs (excluding any leading pinned tabs
/// such as Home) and supports variable tab widths.
/// </summary>
public sealed class TabDragReorderLayout
{
    public readonly record struct TabSlot(double Left, double Width);

    private readonly TabSlot[] _slots;
    private readonly double _gap;
    private readonly double _minLeft;
    private readonly double _maxLeft;
    private readonly double _draggedSlotWidth;

    public int FromIndex { get; }
    public int TargetIndex { get; private set; }
    public double DraggedOffsetX { get; private set; }
    public int Count => _slots.Length;

    public TabDragReorderLayout(IReadOnlyList<TabSlot> slots, int fromIndex, double fallbackGap = 6.0)
    {
        if (slots.Count == 0)
            throw new ArgumentException("At least one draggable tab slot is required.", nameof(slots));
        if (fromIndex < 0 || fromIndex >= slots.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));

        _slots = slots.ToArray();
        FromIndex = fromIndex;
        TargetIndex = fromIndex;

        _gap = _slots.Length >= 2
            ? Math.Max(0, _slots[1].Left - (_slots[0].Left + _slots[0].Width))
            : Math.Max(0, fallbackGap);

        _minLeft = _slots[0].Left;
        var last = _slots[^1];
        _maxLeft = Math.Max(_minLeft, last.Left + last.Width - _slots[fromIndex].Width);
        _draggedSlotWidth = _slots[fromIndex].Width + _gap;
    }

    /// <summary>
    /// Updates the dragged tab's horizontal offset (clamped to the draggable span) and advances
    /// <see cref="TargetIndex"/> whenever the dragged tab's leading edge crosses a neighbour's midpoint.
    /// Returns true if <see cref="TargetIndex"/> changed.
    /// </summary>
    public bool UpdateDrag(double rawDeltaX)
    {
        var originLeft = _slots[FromIndex].Left;
        var draggedLeft = Math.Clamp(originLeft + rawDeltaX, _minLeft, _maxLeft);
        var draggedWidth = _slots[FromIndex].Width;
        var draggedRight = draggedLeft + draggedWidth;
        DraggedOffsetX = draggedLeft - originLeft;

        var previousTarget = TargetIndex;

        // Leading-edge vs neighbour-midpoint comparison works for any combination of tab widths
        // and naturally provides a deadband equal to the inter-tab gap to prevent oscillation.
        while (TargetIndex < _slots.Length - 1)
        {
            var nextOrigIdx = TargetIndex < FromIndex ? TargetIndex : TargetIndex + 1;
            var nextLeft = GetDraggedSlotLeft(TargetIndex) + _draggedSlotWidth;
            var nextMidpoint = nextLeft + _slots[nextOrigIdx].Width / 2.0;

            if (draggedRight > nextMidpoint)
                TargetIndex++;
            else
                break;
        }

        while (TargetIndex > 0)
        {
            var prevOrigIdx = TargetIndex <= FromIndex ? TargetIndex - 1 : TargetIndex;
            var prevLeft = GetDraggedSlotLeft(TargetIndex) - _gap - _slots[prevOrigIdx].Width;
            var prevMidpoint = prevLeft + _slots[prevOrigIdx].Width / 2.0;

            if (draggedLeft < prevMidpoint)
                TargetIndex--;
            else
                break;
        }

        return TargetIndex != previousTarget;
    }

    /// <summary>
    /// Resets the target slot back to <see cref="FromIndex"/> (e.g. when cancelling a drag).
    /// </summary>
    public void ResetTarget()
    {
        TargetIndex = FromIndex;
    }

    /// <summary>
    /// Returns the target X translation for the tab at original index <paramref name="index"/>.
    /// For <see cref="FromIndex"/> this returns the settled slot offset (where the dragged tab
    /// rests when released); during an active drag use <see cref="DraggedOffsetX"/> instead.
    /// </summary>
    public double GetSettledOffsetX(int index)
    {
        if (index == FromIndex)
            return GetDraggedSettledOffset(TargetIndex);

        if (FromIndex < TargetIndex && index > FromIndex && index <= TargetIndex)
            return -_draggedSlotWidth;

        if (FromIndex > TargetIndex && index >= TargetIndex && index < FromIndex)
            return _draggedSlotWidth;

        return 0;
    }

    private double GetDraggedSlotLeft(int targetIndex)
    {
        return _slots[FromIndex].Left + GetDraggedSettledOffset(targetIndex);
    }

    private double GetDraggedSettledOffset(int targetIndex)
    {
        if (targetIndex == FromIndex)
            return 0;

        double offset = 0;
        if (targetIndex > FromIndex)
        {
            for (var i = FromIndex + 1; i <= targetIndex; i++)
                offset += _slots[i].Width + _gap;
            return offset;
        }

        for (var i = targetIndex; i < FromIndex; i++)
            offset -= _slots[i].Width + _gap;
        return offset;
    }
}
