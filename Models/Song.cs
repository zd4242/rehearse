using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;

namespace SongLibrary.Models;

public class Song
{
    public required string Title { get; set; }
    public string? Artist { get; set; }
    public string? YouTubeUrl { get; set; }
    // public List<LoopSection> LoopSections { get; set; } = new List<LoopSection>();
    // public List<TablatureSection> TablatureSections { get; set; } = new List<TablatureSection>();
    public DateTime DateAdded { get; set; } = DateTime.Now;
    public DateTime LastPracticed { get; set; } = DateTime.Now;

    public IList<Guid> ImageIds { get; set; } = [];

    public void AddImage(Bitmap imageBitmap)
    {
        // Image
    }
}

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