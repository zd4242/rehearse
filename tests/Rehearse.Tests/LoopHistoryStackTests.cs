using System.Collections.ObjectModel;
using Rehearse.Features.Shared;
using Rehearse.Models;

namespace Rehearse.Tests;

public class LoopHistoryStackTests
{
    [Fact]
    public void UndoAndRedoPreserveSectionIdsGroupsSelectionAndRippleFlag()
    {
        var items = new ObservableCollection<ILoopItem>();
        var s1 = new LoopSection { Name = "Intro", IsAutoNamed = false, StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromSeconds(10) };
        var s2 = new LoopSection { Name = "Part A 2", IsAutoNamed = true, StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(20) };
        var group = new LoopSectionGroup { Name = "Part A", IsAutoNamed = true, Sections = [s1, s2] };
        items.Add(group);

        var history = new LoopHistoryStack();
        var before = LoopItemsSnapshot.Capture(items, [s2], isRippleModeEnabled: true);
        history.PushUndo(before);

        // Mutate live items
        s2.EndTime = TimeSpan.FromSeconds(25);
        group.Name = "Renamed";

        var current = LoopItemsSnapshot.Capture(items, [s2], isRippleModeEnabled: false);
        var undoTarget = history.Undo(current);
        Assert.NotNull(undoTarget);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);

        var restoredSel = undoTarget!.RestoreInto(items);
        var restoredGroup = Assert.IsType<LoopSectionGroup>(Assert.Single(items));
        Assert.Equal(group.Id, restoredGroup.Id);
        Assert.Equal("Part A", restoredGroup.Name);
        Assert.True(restoredGroup.IsAutoNamed);
        Assert.Equal(2, restoredGroup.Sections.Count);
        Assert.False(restoredGroup.Sections[0].IsAutoNamed);
        Assert.True(restoredGroup.Sections[1].IsAutoNamed);
        Assert.Equal(TimeSpan.FromSeconds(20), restoredGroup.Sections[1].EndTime);
        Assert.Single(restoredSel);
        Assert.Equal(s2.Id, restoredSel[0].Id);
        Assert.True(undoTarget.IsRippleModeEnabled);

        // Redo restores the mutated state
        var redoTarget = history.Redo(LoopItemsSnapshot.Capture(items, restoredSel, undoTarget.IsRippleModeEnabled));
        Assert.NotNull(redoTarget);
        redoTarget!.RestoreInto(items);
        var redoneGroup = Assert.IsType<LoopSectionGroup>(Assert.Single(items));
        Assert.Equal("Renamed", redoneGroup.Name);
        Assert.Equal(TimeSpan.FromSeconds(25), redoneGroup.Sections[1].EndTime);
        Assert.False(redoTarget.IsRippleModeEnabled);
    }

    [Fact]
    public void StackRespectsCapacityAndClearsRedoOnNewPush()
    {
        var history = new LoopHistoryStack(capacity: 2);
        var empty = new LoopItemsSnapshot([], [], false);

        history.PushUndo(empty);
        history.PushUndo(empty);
        history.PushUndo(empty);

        Assert.NotNull(history.Undo(empty));
        Assert.NotNull(history.Undo(empty));
        Assert.Null(history.Undo(empty)); // 3rd push evicted the oldest entry

        Assert.True(history.CanRedo);
        history.PushUndo(empty);
        Assert.False(history.CanRedo);
    }
}
