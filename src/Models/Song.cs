using System.Collections.ObjectModel;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Models.Media;

namespace Rehearse.Models;

public class Song : ReactiveObject
{
    public Guid Id { get; set; }

    [Reactive] public required string Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string Notes { get; set; } = string.Empty;
    [Reactive] public DateTime DateAdded { get; set; } = DateTime.Now;
    [Reactive] public DateTime LastPracticed { get; set; } = DateTime.Now;
    [Reactive] public bool IsFavorite { get; set; }
    [Reactive] public ObservableCollection<MediaBase> Media { get; set; } = [];

    [Reactive] public ObservableCollection<string> Tags { get; set; } = [];

    // The tablature media shown in the split pane beside the main tab, if any.
    public Guid? DockedTablatureMediaId { get; set; }

    public Song()
    {
        Id = Guid.NewGuid(); // will get overwritten by value from json deserialization
    }
}