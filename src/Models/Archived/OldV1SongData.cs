namespace Rehearse.Models.Archived;

public class OldV1SongData
{
    public int Version { get; } = 1;
    public List<OldV1Song> Songs { get; set; } = [];
}