using System.Collections.Generic;
using System.Collections.ObjectModel;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace SongLibrary.Models;

public class Song : ReactiveObject
{
    public Guid Id { get; set; }

    [Reactive] public required string Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string? YouTubeUrl { get; set; }
    [Reactive] public string Notes { get; set; } = string.Empty;
    [Reactive] public DateTime DateAdded { get; set; } = DateTime.Now;
    [Reactive] public DateTime LastPracticed { get; set; } = DateTime.Now;
    [Reactive] public bool IsFavorite { get; set; }
    [Reactive] public ObservableCollection<Guid> ImageIds { get; set; } = [];
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];

    public Song()
    {
        Id = Guid.NewGuid(); // will get overwritten by value from json deserialization
    }

    // public IList<LoopSection> LoopSections { get; set; } = [
    //     new LoopSection { Name = "1!!", StartTime = TimeSpan.FromSeconds(25), EndTime = TimeSpan.FromSeconds(30) },
    //     new LoopSection { Name = "section 2", StartTime = TimeSpan.FromSeconds(110), EndTime = TimeSpan.FromSeconds(113) }
    // ];
}

// public List<TablatureSection> TablatureSections { get; set; } = new List<TablatureSection>();

// public class LoopSection
// {
//     public string Name { get; set; }
//     public TimeSpan StartTime { get; set; }
//     public TimeSpan EndTime { get; set; }
//     public float PlaybackSpeed { get; set; } = 1.0f;
//     public TimeSpan LoopDelay { get; set; } = TimeSpan.Zero;
// }

// public class TablatureSection
// {
//     public string Name { get; set; }
//     public string ImagePath { get; set; }
//     public TimeSpan VideoTimestamp { get; set; }
// }