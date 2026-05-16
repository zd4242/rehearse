using System.Collections.ObjectModel;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Features.Shared.Modals.LinkMedia;

public enum LinkDirection { CurrentIsPrimary, TargetIsPrimary }

public class LinkMediaModalViewModel : ViewModelBase
{
    private readonly VideoMediaBase _currentMedia;

    public bool IsAlreadyLinked { get; }
    public VideoMediaBase? CurrentLinkedMedia { get; }
    public ObservableCollection<VideoMediaBase> AvailableMedia { get; }

    [Reactive] public VideoMediaBase? SelectedMedia { get; set; }
    [Reactive] public LinkDirection Direction { get; set; } = LinkDirection.CurrentIsPrimary;
    [Reactive] public bool IsCurrentPrimary { get; set; } = true;
    [Reactive] public bool IsTargetPrimary { get; set; } = false;

    public bool HasAvailableMedia { get; }

    [ObservableAsProperty] public string? WarningText { get; }
    [ObservableAsProperty] public bool CanConfirmLink { get; }

    public ICommand? CancelCommand { get; set; }
    public ICommand? ConfirmLinkCommand { get; set; }
    public ICommand? UnlinkCommand { get; set; }

    public LinkMediaModalViewModel(
        VideoMediaBase currentMedia,
        IEnumerable<VideoMediaBase> availableMedia,
        VideoMediaBase? currentLinkedMedia)
    {
        _currentMedia = currentMedia;
        IsAlreadyLinked = currentLinkedMedia != null;
        CurrentLinkedMedia = currentLinkedMedia;
        AvailableMedia = new ObservableCollection<VideoMediaBase>(availableMedia);
        HasAvailableMedia = AvailableMedia.Count > 0;
        SelectedMedia = AvailableMedia.FirstOrDefault();

        // Keep the two radio bool props and the Direction enum in sync.
        // DistinctUntilChanged prevents infinite loops since each prop sets the other to its complement.
        this.WhenAnyValue(x => x.IsCurrentPrimary)
            .DistinctUntilChanged()
            .Subscribe(v =>
            {
                IsTargetPrimary = !v;
                Direction = v ? LinkDirection.CurrentIsPrimary : LinkDirection.TargetIsPrimary;
            });

        this.WhenAnyValue(x => x.IsTargetPrimary)
            .DistinctUntilChanged()
            .Subscribe(v =>
            {
                IsCurrentPrimary = !v;
            });

        this.WhenAnyValue(x => x.SelectedMedia, x => x.Direction)
            .Select(_ => ComputeWarning())
            .ToPropertyEx(this, x => x.WarningText);

        this.WhenAnyValue(x => x.SelectedMedia)
            .Select(m => m != null)
            .ToPropertyEx(this, x => x.CanConfirmLink);
    }

    private string? ComputeWarning()
    {
        if (SelectedMedia == null)
            return null;

        var receiver = Direction == LinkDirection.CurrentIsPrimary ? SelectedMedia : _currentMedia;
        var count = receiver.AllLoopSections.Count();

        return count > 0
            ? $"This will overwrite {count} existing section{(count == 1 ? "" : "s")} on \"{receiver.Title}\"."
            : null;
    }
}
