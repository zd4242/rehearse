using Avalonia.Media;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Models;

namespace Rehearse.Features.Shared;

public enum BoundaryEdge { Start, End }

/// <summary>
/// Selection, looping, and structure state for one video's loop items. It observes the media's
/// Items collection, which outlives this manager, so it must be disposed to detach from it.
/// </summary>
public class LoopingManager : ReactiveObject, IDisposable
{
    // Group base palette — distinct hues used by groups and by top-level loose sections.
    // (Loose sections cycle through the same palette by position; group members shade
    //  their parent group's base color, so they never collide visually with this set.)
    internal static readonly Color[] BasePalette =
    [
        Color.FromArgb(255, 33,  150, 243),
        Color.FromArgb(255, 76,  175, 80),
        Color.FromArgb(255, 255, 193, 7),
        Color.FromArgb(255, 244, 67,  54),
        Color.FromArgb(255, 156, 39,  176),
        Color.FromArgb(255, 0,   188, 212),
        Color.FromArgb(255, 255, 87,  34),
    ];

    private const int _minLoopIntroTicks = 1;
    private const int _maxLoopIntroTicks = 8;

    [Reactive] public ObservableCollection<ILoopItem> Items { get; set; } = [];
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
    [ObservableAsProperty] public LoopSection? SingleSelectedSection { get; }
    [ObservableAsProperty] public string? SingleSelectedDurationText { get; }
    [ObservableAsProperty] public SelectionMode CurrentLoopSectionSelectionMode { get; }

    private readonly CompositeDisposable _disposables = new();

    // Each group's Sections handler, so they can be detached when the group leaves Items
    private readonly Dictionary<LoopSectionGroup, NotifyCollectionChangedEventHandler> _groupSubs = new();

    // The Items collection currently observed, kept so it can be detached when Items is replaced
    private INotifyCollectionChanged? _itemsCollection;

    public IReadOnlyList<LoopSection> AllLoopSections =>
        Items.SelectMany(i => i is LoopSectionGroup g
            ? (IEnumerable<LoopSection>)g.Sections
            : [(LoopSection)i]).ToList();

    // Live-updated view of just the groups in Items. Kept in sync as Items changes so the
    // timeline can bind to a stable INotifyCollectionChanged source. Updated with individual
    // Remove/Insert/Move changes rather than Reset, so observers always get OldItems/NewItems.
    [Reactive] public ObservableCollection<LoopSectionGroup> LoopGroups { get; private set; } = [];

    private void RefreshLoopGroups()
    {
        var current = Items.OfType<LoopSectionGroup>().ToList();
        var groups = LoopGroups;

        for (int i = groups.Count - 1; i >= 0; i--)
        {
            if (!current.Contains(groups[i]))
                groups.RemoveAt(i);
        }

        for (int i = 0; i < current.Count; i++)
        {
            var existingIndex = groups.IndexOf(current[i]);
            if (existingIndex < 0)
                groups.Insert(i, current[i]);
            else if (existingIndex != i)
                groups.Move(existingIndex, i);
        }
    }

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

                var collectionChanges = Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sections.CollectionChanged += h,
                        h => sections.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default);

                return collectionChanges
                    .Select(_ =>
                    {
                        var currentSections = sections.ToList();

                        if (currentSections.Count == 0)
                        {
                            return Observable.Return(currentSections);
                        }

                        var itemPropertyChanges = currentSections
                            .Select(section => section.WhenAnyValue(s => s.StartTime, s => s.EndTime).Select(_ => Unit.Default))
                            .Merge();

                        return itemPropertyChanges
                            .Select(_ => currentSections)
                            .StartWith(currentSections);
                    })
                    .Switch();
            })
            .Switch()
            .Publish()
            .RefCount();

        selectedSectionsChanged
            .Select(s => s.Any() ? s.Min(x => x.StartTime) : null)
            .ToPropertyEx(this, x => x.LoopingStartTime)
            .DisposeWith(_disposables);

        selectedSectionsChanged
            .Select(s => s.Any() ? s.Max(x => x.EndTime) : null)
            .ToPropertyEx(this, x => x.LoopingEndTime)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.LoopingStartTime, x => x.LoopingEndTime)
            .Select(t => t.Item1.HasValue && t.Item2.HasValue && t.Item1 < t.Item2)
            .ToPropertyEx(this, x => x.LoopSectionTimesValid)
            .DisposeWith(_disposables);

        selectedSectionsChanged
            .Select(s => s.Count == 1)
            .ToPropertyEx(this, x => x.SingleActiveLoopSection)
            .DisposeWith(_disposables);

        selectedSectionsChanged
            .Select(s => s.Count == 1 ? s[0] : null)
            .ToPropertyEx(this, x => x.SingleSelectedSection)
            .DisposeWith(_disposables);

        selectedSectionsChanged
            .Select(s =>
            {
                if (s.Count != 1 || !s[0].StartTime.HasValue || !s[0].EndTime.HasValue)
                    return null;

                var len = s[0].EndTime!.Value - s[0].StartTime!.Value;
                if (len < TimeSpan.Zero)
                    return null;

                return $"{len.TotalSeconds:0.00}s";
            })
            .ToPropertyEx(this, x => x.SingleSelectedDurationText)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.MultiLoopSectionModeActive)
            .Select(isActive => isActive
                ? SelectionMode.Multiple | SelectionMode.Toggle
                : SelectionMode.Single)
            .ToPropertyEx(this, x => x.CurrentLoopSectionSelectionMode)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.PreviewedLoopSections)
            .Subscribe(previewed =>
            {
                foreach (var s in AllLoopSections)
                    s.IsPreviewHighlighted = previewed?.Contains(s) ?? false;
            })
            .DisposeWith(_disposables);

        // Keep per-section IsSelected and per-group SelectionState in sync with
        // SelectedLoopSections so XAML can bind directly to those reactive flags.
        this.WhenAnyValue(x => x.SelectedLoopSections)
            .Select(sel =>
            {
                if (sel == null) return Observable.Return(Unit.Default);
                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => sel.CollectionChanged += h,
                        h => sel.CollectionChanged -= h)
                    .Select(_ => Unit.Default)
                    .StartWith(Unit.Default);
            })
            .Switch()
            .Subscribe(_ => SyncSelectionFlags())
            .DisposeWith(_disposables);

        // React to Items collection (top-level) changes + each group's Sections changes.
        this.WhenAnyValue(x => x.Items)
            .Subscribe(items =>
            {
                DetachItemsCollection();
                _itemsCollection = items;
                if (_itemsCollection != null)
                    _itemsCollection.CollectionChanged += OnItemsCollectionChanged;
                SyncGroupSubscriptions();
                OnStructureChanged();
            })
            .DisposeWith(_disposables);
    }

    public void Dispose()
    {
        _disposables.Dispose();
        DetachItemsCollection();
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncGroupSubscriptions();
        OnStructureChanged();
    }

    /// <summary>
    /// Everything derived from the shape of Items, refreshed after any top-level or in-group change.
    /// </summary>
    private void OnStructureChanged()
    {
        AssignItemColors();
        WireSectionGroupBackRefs();
        SyncSelectionFlags();
        RefreshLoopGroups();
        this.RaisePropertyChanged(nameof(AllLoopSections));
    }

    // Diffed against Items rather than driven by the change's OldItems/NewItems, which a Reset
    // (e.g. Clear) leaves empty.
    private void SyncGroupSubscriptions()
    {
        var current = Items?.OfType<LoopSectionGroup>().ToHashSet() ?? [];

        foreach (var stale in _groupSubs.Keys.Where(g => !current.Contains(g)).ToList())
            UnsubscribeGroup(stale);

        foreach (var group in current)
            SubscribeGroup(group);
    }

    private void DetachItemsCollection()
    {
        if (_itemsCollection != null)
            _itemsCollection.CollectionChanged -= OnItemsCollectionChanged;
        _itemsCollection = null;

        foreach (var (group, handler) in _groupSubs.ToList())
            group.Sections.CollectionChanged -= handler;
        _groupSubs.Clear();
    }

    private void SubscribeGroup(LoopSectionGroup group)
    {
        if (_groupSubs.ContainsKey(group)) return;
        NotifyCollectionChangedEventHandler handler = (_, _) => OnStructureChanged();
        group.Sections.CollectionChanged += handler;
        _groupSubs[group] = handler;
    }

    private void UnsubscribeGroup(LoopSectionGroup group)
    {
        if (!_groupSubs.TryGetValue(group, out var handler)) return;
        group.Sections.CollectionChanged -= handler;
        _groupSubs.Remove(group);
        // Clear back-refs on its (now ex-)sections so they don't dangle.
        foreach (var s in group.Sections)
            if (s.Group == group)
                s.Group = null;
    }

    private void WireSectionGroupBackRefs()
    {
        foreach (var item in Items)
        {
            if (item is LoopSectionGroup g)
                foreach (var s in g.Sections)
                    s.Group = g;
            else if (item is LoopSection s)
                s.Group = null;
        }
    }

    private void SyncSelectionFlags()
    {
        var selectedSet = SelectedLoopSections?.ToHashSet() ?? new HashSet<LoopSection>();
        foreach (var s in AllLoopSections)
            s.IsSelected = selectedSet.Contains(s);

        foreach (var group in Items.OfType<LoopSectionGroup>())
        {
            if (group.Sections.Count == 0)
            {
                group.SelectionState = false;
                continue;
            }
            int n = 0;
            foreach (var s in group.Sections)
                if (selectedSet.Contains(s)) n++;
            group.SelectionState = n == 0 ? false : n == group.Sections.Count ? true : (bool?)null;
        }
    }

    private void AssignItemColors()
    {
        int paletteIdx = 0;
        foreach (var item in Items)
        {
            var color = BasePalette[paletteIdx % BasePalette.Length];
            paletteIdx++;

            if (item is LoopSectionGroup g)
            {
                g.BaseColor = color;
                g.ColorBrush = new SolidColorBrush(color);

                for (int j = 0; j < g.Sections.Count; j++)
                {
                    var shade = ShadeForGroupMember(color, j, g.Sections.Count);
                    g.Sections[j].SectionColor = shade;
                    g.Sections[j].ColorBrush = new SolidColorBrush(shade);
                }
            }
            else if (item is LoopSection s)
            {
                s.SectionColor = color;
                s.ColorBrush = new SolidColorBrush(color);
            }
        }
    }

    // Shade a group base color across its members. Spreads lightness within a dark-UI-safe band
    // with a subtle hue shift so members stay vibrant and distinct while reading as one family.
    private static Color ShadeForGroupMember(Color baseColor, int idx, int count)
    {
        if (count <= 1)
            return baseColor;

        var (h, s, l) = RgbToHsl(baseColor);
        double offset = (double)idx / (count - 1) - 0.5;
        double centerL = Math.Clamp(l, 0.50, 0.60);
        double targetL = Math.Clamp(centerL + offset * 0.26, 0.44, 0.72);
        double targetS = Math.Clamp(s < 0.55 ? s + 0.12 : s, 0.0, 0.95);
        double targetH = (h + offset * (20.0 / 360.0) + 1.0) % 1.0;
        var (r, gC, b) = HslToRgb(targetH, targetS, targetL);
        return Color.FromArgb(baseColor.A, r, gC, b);
    }

    private static (double H, double S, double L) RgbToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double h = 0, s, l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-9)
        {
            h = 0; s = 0;
        }
        else
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6.0;
        }
        return (h, s, l);
    }

    private static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        double r, g, b;
        if (s < 1e-9)
        {
            r = g = b = l;
        }
        else
        {
            double Hue2Rgb(double p, double q, double t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                if (t < 1.0 / 2) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                return p;
            }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = Hue2Rgb(p, q, h + 1.0 / 3);
            g = Hue2Rgb(p, q, h);
            b = Hue2Rgb(p, q, h - 1.0 / 3);
        }
        return ((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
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
