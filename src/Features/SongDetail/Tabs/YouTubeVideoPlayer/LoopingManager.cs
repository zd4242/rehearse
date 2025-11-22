using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Models;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public class LoopingManager : ReactiveObject
{
    private const int _minLoopIntroTicks = 1;
    private const int _maxLoopIntroTicks = 8;

    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    [Reactive] public ObservableCollection<LoopSection> SelectedLoopSections { get; set; } = [];
    [Reactive] public bool LoopingActive { get; set; }
    [Reactive] public bool PlayLoopIntroTicks { get; set; }
    [Reactive] public int NumLoopIntroTicks { get; set; } = 3;
    [Reactive] public bool MultiLoopSectionModeActive { get; set; }

    [ObservableAsProperty] public TimeSpan? LoopingStartTime { get; }
    [ObservableAsProperty] public TimeSpan? LoopingEndTime { get; }
    [ObservableAsProperty] public bool LoopSectionTimesValid { get; }
    [ObservableAsProperty] public bool SingleActiveLoopSection { get; }
    [ObservableAsProperty] public SelectionMode CurrentLoopSectionSelectionMode { get; }

    public LoopingManager()
    {
        // Create an observable that fires whenever the collection of selected sections changes.
        var selectedSectionsChanged = this.WhenAnyValue(x => x.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null || !sections.Any())
                {
                    // If there are no selected sections, return an observable that fires once with an empty list.
                    return Observable.Return(Enumerable.Empty<LoopSection>().ToList() as IReadOnlyList<LoopSection>);
                }

                // Create an observable that fires when an item is added or removed.
                var collectionChanges = Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => sections.ToList() as IReadOnlyList<LoopSection>);

                // Create an observable for each item that fires when its StartTime or EndTime changes.
                // Then, merge them all into a single stream.
                var itemPropertyChanges = sections
                    .Select(section => section.WhenAnyValue(s => s.StartTime, s => s.EndTime))
                    .Merge()
                    .Select(_ => sections.ToList() as IReadOnlyList<LoopSection>);

                // Combine the two triggers. Now, the stream will fire EITHER when the collection
                // changes OR when a property on an item changes.
                // StartWith the initial list to provide an immediate value.
                return collectionChanges.Merge(itemPropertyChanges)
                    .StartWith(sections.ToList());
            })
            .Switch();

        // Calculate aggregate properties based on the selected sections.
        selectedSectionsChanged
            .Select(s => s.Any() ? s.Min(x => x.StartTime) : null)
            .ToPropertyEx(this, x => x.LoopingStartTime);

        selectedSectionsChanged
            .Select(s => s.Any() ? s.Max(x => x.EndTime) : null)
            .ToPropertyEx(this, x => x.LoopingEndTime);

        this.WhenAnyValue(x => x.LoopingStartTime, x => x.LoopingEndTime)
            .Select(t => t.Item1.HasValue && t.Item2.HasValue && t.Item1 < t.Item2)
            .ToPropertyEx(this, x => x.LoopSectionTimesValid);

        selectedSectionsChanged
            .Select(s => s.Count == 1)
            .ToPropertyEx(this, x => x.SingleActiveLoopSection);

        this.WhenAnyValue(x => x.MultiLoopSectionModeActive)
            .Select(isActive => isActive
                ? SelectionMode.Multiple | SelectionMode.Toggle
                : SelectionMode.Single)
            .ToPropertyEx(this, x => x.CurrentLoopSectionSelectionMode);
    }

    public void IncreaseNumLoopIntroTicks(int amount = 1)
    {
        NumLoopIntroTicks = Math.Max(_minLoopIntroTicks, Math.Min(_maxLoopIntroTicks, NumLoopIntroTicks + amount));
    }

    public void DecreaseNumLoopIntroTicks(int amount = 1)
    {
        NumLoopIntroTicks = Math.Max(_minLoopIntroTicks, Math.Min(_maxLoopIntroTicks, NumLoopIntroTicks - amount));
    }
}