using Rehearse.Enums;

namespace Rehearse.Models;

public class SongData
{
    public const SongVersion CurrentVersion = SongVersion.V3;

    public SongVersion Version { get; } = CurrentVersion;
    public List<Song> Songs { get; set; } = [];
}
