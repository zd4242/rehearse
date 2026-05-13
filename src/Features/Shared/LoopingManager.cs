using Avalonia.Media;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Models;

namespace Rehearse.Features.Shared;

public enum BoundaryEdge { Start, End }

public class LoopingManager : ReactiveObject
{
    internal static readonly Color[] SectionPalette =
    [
        Color.FromArgb(255, 33,  150, 243),
        Color.FromArgb(255, 76,  175, 80),
        Color.FromArgb(255, 255, 193, 7),
        Color.FromArgb(255, 244, 67,  54),
        Color.FromArgb(255, 156, 39,  176),
    ];

    private const int _minLoopIntroTicks = 1;
    private const int _maxLoopIntroTicks = 8;

    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    [Reactive] public ObservableCollection<LoopSection> SelectedLoopSections { get; set; } = [];
    [Reactive] public IReadOnlyList<LoopSection>? PreviewedLoopSections { get; set; }
    [Reactive] public bool LoopingActive { get; set; }
    [Reactive] public bool PlayLoopIntroTicks { get; set; }
    [Reactive] public int NumLoopIntroTicks { get; set; } = 3;
    [Reactive] public bool MultiLoopSectionModeActive { get; set; }

    // Boundary audio preview — used by LoopBoundaryAudioPreviewController to audition
    // a short window at the start/end of a loop section while the user fine-tunes it.
    [Reactive] public bool IsAudioPreviewingBoundary { get; set; }
    [Reactive] public BoundaryEdge? AudioPreviewEdge { get; set; }
    [Reactive] public TimeSpan? AudioPreviewWindowStart { get; set; }
    [Reactive] public TimeSpan? AudioPreviewWindowEnd { get; set; }

    [ObservableAsProperty] public TimeSpan? LoopingStartTime { get; }
    [ObservableAsProperty] public TimeSpan? LoopingEndTime { get; }
    [ObservableAsProperty] public bool LoopSectionTimesValid { get; }
    [ObservableAsProperty] public bool SingleActiveLoopSection { get; }
    [ObservableAsProperty] public SelectionMode CurrentLoopSectionSelectionMode { get; }

    public LoopingManager()
    {
        // Create an observable that fires whenever the collection of selected sections changes.
        // OR when the StartTime/EndTime of any *currently* selected section changes.
        var selectedSectionsChanged = this.WhenAnyValue(x => x.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null)
                {
                    return Observable.Return(Array.Empty<LoopSection>() as IReadOnlyList<LoopSection>);
                }

                // 1. Emit a signal immediately, and whenever the collection's contents change
                var collectionChanges = Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default);

                // 2. Each time the collection changes, switch over and re-subscribe to the NEW current items
                return collectionChanges
                    .Select(_ =>
                    {
                        var currentSections = sections.ToList();

                        if (currentSections.Count == 0)
                        {
                            return Observable.Return(currentSections);
                        }

                        // Track property changes for all currently selected items
                        var itemPropertyChanges = currentSections
                            .Select(section => section.WhenAnyValue(s => s.StartTime, s => s.EndTime).Select(_ => Unit.Default))
                            .Merge();

                        // Fire immediately with the current sections, then again whenever a property changes
                        return itemPropertyChanges
                            .Select(_ => currentSections)
                            .StartWith(currentSections);
                    })
                    .Switch(); // Unsubscribe from old item properties when the collection changes
            })
            .Switch()
            .Publish() // Share this single pipeline with the 4 aggregate properties below
            .RefCount();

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

        this.WhenAnyValue(x => x.PreviewedLoopSections)
            .Subscribe(previewed =>
            {
                foreach (var s in LoopSections)
                    s.IsPreviewHighlighted = previewed?.Contains(s) ?? false;
            });

        this.WhenAnyValue(x => x.LoopSections)
            .Select(sections =>
                Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => sections)
                    .StartWith(sections))
            .Switch()
            .Subscribe(AssignSectionColors);
    }

    private static void AssignSectionColors(ObservableCollection<LoopSection> sections)
    {
        for (int i = 0; i < sections.Count; i++)
        {
            var color = SectionPalette[i % SectionPalette.Length];
            sections[i].SectionColor = color;
            sections[i].ColorBrush = new SolidColorBrush(color);
        }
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