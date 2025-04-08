using System.Collections.Generic;
using System.Collections.ObjectModel;
using ReactiveUI;

namespace SongLibrary.Models;

public class Song : ReactiveObject
{
    private Guid _id;
    public Guid Id
    {
        get => _id;
        init => _id = value;
    }

    private string _title = string.Empty;
    public required string Title
    {
        get => _title;
        set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    private string? _artist;
    public string? Artist
    {
        get => _artist;
        set => this.RaiseAndSetIfChanged(ref _artist, value);
    }

    private string? _youTubeUrl;
    public string? YouTubeUrl
    {
        get => _youTubeUrl;
        set => this.RaiseAndSetIfChanged(ref _youTubeUrl, value);
    }

    private string _notes = string.Empty;
    public string Notes
    {
        get => _notes;
        set => this.RaiseAndSetIfChanged(ref _notes, value);
    }

    private DateTime _dateAdded = DateTime.Now;
    public DateTime DateAdded
    {
        get => _dateAdded;
        set => this.RaiseAndSetIfChanged(ref _dateAdded, value);
    }

    private DateTime _lastPracticed = DateTime.Now;
    public DateTime LastPracticed
    {
        get => _lastPracticed;
        set => this.RaiseAndSetIfChanged(ref _lastPracticed, value);
    }

    private bool _isFavorite;
    public bool IsFavorite
    {
        get => _isFavorite;
        set => this.RaiseAndSetIfChanged(ref _isFavorite, value);
    }

    private ObservableCollection<Guid> _imageIds = new();
    public ObservableCollection<Guid> ImageIds
    {
        get => _imageIds;
        set => this.RaiseAndSetIfChanged(ref _imageIds, value);
    }

    public Song()
    {
        _id = Guid.NewGuid(); // will get overwritten by value from json deserialization
    }

    public IList<LoopSection> LoopSections { get; set; } = [
        new LoopSection { Name = "1!!", StartTime = TimeSpan.FromSeconds(25), EndTime = TimeSpan.FromSeconds(30) },
        new LoopSection { Name = "section 2", StartTime = TimeSpan.FromSeconds(110), EndTime = TimeSpan.FromSeconds(113) }
    ];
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