using Rehearse.Enums;

namespace Rehearse.Models;

public class SongData
{
    public SongVersion Version { get; } = SongVersion.V3;
    public List<Song> Songs { get; set; } = [];
}