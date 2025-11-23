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
    [Reactive] public ObservableCollection<SongMediaBase> Media { get; set; } = [];

    [Reactive] public ObservableCollection<string> Tags { get; set; } = [];

    public Song()
    {
        Id = Guid.NewGuid(); // will get overwritten by value from json deserialization
    }
}