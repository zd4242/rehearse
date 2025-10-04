using Rehearse.Enums;

namespace Rehearse.Models.Archived;

public class OldV1SongData
{
    public SongVersion Version { get; } = SongVersion.V1;
    public List<OldV1Song> Songs { get; set; } = [];
}