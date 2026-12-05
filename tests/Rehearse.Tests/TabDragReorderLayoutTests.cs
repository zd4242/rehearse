using Rehearse.Features.SongDetail;

namespace Rehearse.Tests;

public class TabDragReorderLayoutTests
{
    private const double Gap = 6.0;

    private static TabDragReorderLayout.TabSlot[] BuildSlots(double startLeft, params double[] widths)
    {
        var slots = new TabDragReorderLayout.TabSlot[widths.Length];
        var x = startLeft;
        for (var i = 0; i < widths.Length; i++)
        {
            slots[i] = new TabDragReorderLayout.TabSlot(x, widths[i]);
            x += widths[i] + Gap;
        }
        return slots;
    }

    [Fact]
    public void DraggingRightPastNeighbourMidpointSwapsAndShiftsNeighbourLeft()
    {
        // Three equal-width tabs (150px) starting after a 42px Home tab.
        var slots = BuildSlots(42, 150, 150, 150);
        var layout = new TabDragReorderLayout(slots, fromIndex: 0);

        // Just before neighbour 1's midpoint (delta = 81px: right edge at 42+81+150=273 == 198+75).
        Assert.False(layout.UpdateDrag(81));
        Assert.Equal(0, layout.TargetIndex);
        Assert.Equal(0, layout.GetSettledOffsetX(1));

        // Cross neighbour 1's midpoint.
        Assert.True(layout.UpdateDrag(82));
        Assert.Equal(1, layout.TargetIndex);
        Assert.Equal(-(150 + Gap), layout.GetSettledOffsetX(1));
        Assert.Equal(0, layout.GetSettledOffsetX(2));
        Assert.Equal(150 + Gap, layout.GetSettledOffsetX(0));
    }

    [Fact]
    public void WideTabDraggedPastNarrowTabSwapsBeforeHittingRightClamp()
    {
        // Wide tab (300px) followed by narrow tab (140px).
        var slots = BuildSlots(42, 300, 140);
        var layout = new TabDragReorderLayout(slots, fromIndex: 0);

        // Narrow tab sits at [348, 488], midpoint = 418.
        // Wide tab right edge starts at 342; crossing 418 needs delta > 76 (max clamp is 146).
        Assert.False(layout.UpdateDrag(76));
        Assert.Equal(0, layout.TargetIndex);

        Assert.True(layout.UpdateDrag(77));
        Assert.Equal(1, layout.TargetIndex);
        Assert.Equal(-(300 + Gap), layout.GetSettledOffsetX(1));
        Assert.Equal(140 + Gap, layout.GetSettledOffsetX(0));
    }

    [Fact]
    public void NarrowTabDraggedPastWideTabHasHysteresisDeadbandAndDoesNotOscillate()
    {
        // Narrow tab (140px) followed by wide tab (300px).
        var slots = BuildSlots(0, 140, 300);
        var layout = new TabDragReorderLayout(slots, fromIndex: 0);

        // Wide tab sits at [146, 446], midpoint = 296.
        // Narrow tab right edge crosses 296 at delta = 157 (left = 157).
        Assert.True(layout.UpdateDrag(157));
        Assert.Equal(1, layout.TargetIndex);

        // Pulling back slightly within the 6px gap deadband (left = 152, wide tab new midpoint = 150)
        // must NOT oscillate back to index 0.
        Assert.False(layout.UpdateDrag(152));
        Assert.Equal(1, layout.TargetIndex);

        // Pulling past the wide tab's new midpoint (150) swaps back to index 0.
        Assert.True(layout.UpdateDrag(149));
        Assert.Equal(0, layout.TargetIndex);
        Assert.Equal(0, layout.GetSettledOffsetX(1));
    }

    [Fact]
    public void FastDragAcrossMultipleTabsLandsOnFinalSlotWithExactLayout()
    {
        var slots = BuildSlots(42, 140, 200, 160, 180);
        var layout = new TabDragReorderLayout(slots, fromIndex: 0);

        // Large positive delta clamps to the right end of the strip and advances across all tabs.
        Assert.True(layout.UpdateDrag(2000));
        Assert.Equal(3, layout.TargetIndex);

        // Verify clamped dragged offset matches the final settled slot exactly.
        var expectedSettled = (200 + Gap) + (160 + Gap) + (180 + Gap);
        Assert.Equal(expectedSettled, layout.DraggedOffsetX);
        Assert.Equal(expectedSettled, layout.GetSettledOffsetX(0));

        // All displaced tabs shifted left by the dragged tab's slot width.
        Assert.Equal(-(140 + Gap), layout.GetSettledOffsetX(1));
        Assert.Equal(-(140 + Gap), layout.GetSettledOffsetX(2));
        Assert.Equal(-(140 + Gap), layout.GetSettledOffsetX(3));
    }

    [Fact]
    public void DraggingLeftClampsAtFirstDraggableTabAndCannotEnterPinnedArea()
    {
        var slots = BuildSlots(42, 140, 200, 160);
        var layout = new TabDragReorderLayout(slots, fromIndex: 2);

        Assert.True(layout.UpdateDrag(-2000));
        Assert.Equal(0, layout.TargetIndex);

        // Clamped left edge equals slots[0].Left (42).
        Assert.Equal(42, slots[2].Left + layout.DraggedOffsetX);
        Assert.Equal(slots[0].Left - slots[2].Left, layout.GetSettledOffsetX(2));
        Assert.Equal(160 + Gap, layout.GetSettledOffsetX(0));
        Assert.Equal(160 + Gap, layout.GetSettledOffsetX(1));
    }

    [Fact]
    public void ResetTargetRestoresAllOffsetsToZero()
    {
        var slots = BuildSlots(42, 150, 150, 150);
        var layout = new TabDragReorderLayout(slots, fromIndex: 0);

        layout.UpdateDrag(300);
        Assert.Equal(2, layout.TargetIndex);

        layout.ResetTarget();
        Assert.Equal(0, layout.TargetIndex);
        Assert.Equal(0, layout.GetSettledOffsetX(0));
        Assert.Equal(0, layout.GetSettledOffsetX(1));
        Assert.Equal(0, layout.GetSettledOffsetX(2));
    }
}
