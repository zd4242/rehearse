using System.Collections.ObjectModel;
using Rehearse.Models;

namespace Rehearse.Features.Shared;

public sealed record LoopSectionMemento(
    Guid Id,
    string? Name,
    TimeSpan? StartTime,
    TimeSpan? EndTime,
    bool IsAutoNamed = false);

public sealed record LoopGroupMemento(
    Guid Id,
    string? Name,
    bool IsCollapsed,
    IReadOnlyList<LoopSectionMemento> Sections,
    bool IsAutoNamed = false);

public sealed record LoopItemsSnapshot(
    IReadOnlyList<object> Items,
    IReadOnlyList<Guid> SelectedSectionIds,
    bool IsRippleModeEnabled)
{
    public static LoopItemsSnapshot Capture(
        IEnumerable<ILoopItem> items,
        IEnumerable<LoopSection> selectedSections,
        bool isRippleModeEnabled)
    {
        var captured = new List<object>();
        foreach (var item in items)
        {
            if (item is LoopSection s)
            {
                captured.Add(new LoopSectionMemento(s.Id, s.Name, s.StartTime, s.EndTime, s.IsAutoNamed));
            }
            else if (item is LoopSectionGroup g)
            {
                var groupSections = g.Sections
                    .Select(gs => new LoopSectionMemento(gs.Id, gs.Name, gs.StartTime, gs.EndTime, gs.IsAutoNamed))
                    .ToList();
                captured.Add(new LoopGroupMemento(g.Id, g.Name, g.IsCollapsed, groupSections, g.IsAutoNamed));
            }
        }

        var selectedIds = selectedSections.Select(s => s.Id).ToList();
        return new LoopItemsSnapshot(captured, selectedIds, isRippleModeEnabled);
    }

    /// <summary>
    /// Restores this snapshot in-place into <paramref name="targetItems"/> so linked videos sharing
    /// the same <see cref="ObservableCollection{ILoopItem}"/> stay synchronized.
    /// </summary>
    public List<LoopSection> RestoreInto(ObservableCollection<ILoopItem> targetItems)
    {
        targetItems.Clear();
        var byId = new Dictionary<Guid, LoopSection>();

        foreach (var entry in Items)
        {
            if (entry is LoopSectionMemento sm)
            {
                var section = Materialize(sm);
                byId[section.Id] = section;
                targetItems.Add(section);
            }
            else if (entry is LoopGroupMemento gm)
            {
                var group = new LoopSectionGroup
                {
                    Id = gm.Id,
                    Name = gm.Name,
                    IsAutoNamed = gm.IsAutoNamed,
                    IsCollapsed = gm.IsCollapsed,
                    Sections = new ObservableCollection<LoopSection>()
                };

                foreach (var child in gm.Sections)
                {
                    var section = Materialize(child);
                    byId[section.Id] = section;
                    group.Sections.Add(section);
                }

                targetItems.Add(group);
            }
        }

        var restoredSelection = new List<LoopSection>();
        foreach (var id in SelectedSectionIds)
        {
            if (byId.TryGetValue(id, out var section))
                restoredSelection.Add(section);
        }

        return restoredSelection;
    }

    private static LoopSection Materialize(LoopSectionMemento m) => new()
    {
        Id = m.Id,
        Name = m.Name,
        IsAutoNamed = m.IsAutoNamed,
        StartTime = m.StartTime,
        EndTime = m.EndTime
    };
}

/// <summary>
/// Bounded per-video in-memory Undo/Redo history stack for loop section edits.
/// </summary>
public sealed class LoopHistoryStack
{
    public const int DefaultCapacity = 50;

    private readonly int _capacity;
    private readonly LinkedList<LoopItemsSnapshot> _undo = new();
    private readonly Stack<LoopItemsSnapshot> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public LoopHistoryStack(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public void PushUndo(LoopItemsSnapshot snapshot)
    {
        _undo.AddLast(snapshot);
        while (_undo.Count > _capacity)
            _undo.RemoveFirst();

        _redo.Clear();
    }

    public LoopItemsSnapshot? Undo(LoopItemsSnapshot currentState)
    {
        if (_undo.Count == 0)
            return null;

        var previous = _undo.Last!.Value;
        _undo.RemoveLast();
        _redo.Push(currentState);
        return previous;
    }

    public LoopItemsSnapshot? Redo(LoopItemsSnapshot currentState)
    {
        if (_redo.Count == 0)
            return null;

        var next = _redo.Pop();
        _undo.AddLast(currentState);
        while (_undo.Count > _capacity)
            _undo.RemoveFirst();

        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
