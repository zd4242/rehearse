using System.Collections.ObjectModel;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class MediaLinkService : IMediaLinkService
{
    public void WireLinkedPairs(IEnumerable<Song> songs)
    {
        var allVideoMedia = new Dictionary<Guid, VideoMediaBase>();
        foreach (var m in songs.SelectMany(s => s.Media.OfType<VideoMediaBase>()).Where(m => m.Id != Guid.Empty))
            allVideoMedia.TryAdd(m.Id, m);

        var processed = new HashSet<Guid>();

        foreach (var media in allVideoMedia.Values.Where(m => m.LinkedMediaId.HasValue))
        {
            if (processed.Contains(media.Id))
                continue;

            if (!allVideoMedia.TryGetValue(media.LinkedMediaId!.Value, out var linked))
            {
                media.LinkedMediaId = null;
                media.IsLinkPrimary = false;
                continue;
            }

            var primary = media.IsLinkPrimary ? media : linked;
            var secondary = media.IsLinkPrimary ? linked : media;
            secondary.LoopSections = primary.LoopSections;

            processed.Add(media.Id);
            processed.Add(linked.Id);
        }
    }

    public void Link(VideoMediaBase primary, VideoMediaBase secondary)
    {
        primary.LinkedMediaId = secondary.Id;
        primary.IsLinkPrimary = true;
        secondary.LinkedMediaId = primary.Id;
        secondary.IsLinkPrimary = false;
        secondary.LoopSections = primary.LoopSections;
        secondary.IsLocked = primary.IsLocked;
    }

    public void Unlink(VideoMediaBase media, Song song)
    {
        var linkedMedia = GetLinkedMedia(media, song);

        if (linkedMedia != null)
        {
            var secondary = media.IsLinkPrimary ? linkedMedia : media;
            var primary = media.IsLinkPrimary ? media : linkedMedia;

            secondary.LoopSections = new ObservableCollection<LoopSection>(primary.LoopSections.ToList());

            primary.LinkedMediaId = null;
            primary.IsLinkPrimary = false;
            secondary.LinkedMediaId = null;
            secondary.IsLinkPrimary = false;
        }
        else
        {
            media.LinkedMediaId = null;
            media.IsLinkPrimary = false;
        }
    }

    public VideoMediaBase? GetLinkedMedia(VideoMediaBase media, Song song)
    {
        if (!media.LinkedMediaId.HasValue)
            return null;

        return song.Media
            .OfType<VideoMediaBase>()
            .FirstOrDefault(m => m.Id == media.LinkedMediaId.Value);
    }
}
