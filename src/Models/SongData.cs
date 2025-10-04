namespace Rehearse.Models;

public class SongData
{
    public int Version { get; } = 2;
    public List<Song> Songs { get; set; } = [];
}