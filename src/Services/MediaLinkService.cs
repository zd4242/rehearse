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
            secondary.Items = primary.Items;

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
        secondary.Items = primary.Items;
        secondary.IsLocked = primary.IsLocked;
        secondary.IsRippleModeEnabled = primary.IsRippleModeEnabled;
    }

    public void Unlink(VideoMediaBase media, Song song)
    {
        var linkedMedia = GetLinkedMedia(media, song);

        if (linkedMedia != null)
        {
            var secondary = media.IsLinkPrimary ? linkedMedia : media;
            var primary = media.IsLinkPrimary ? media : linkedMedia;

            // Deep copy: sharing section instances would keep edits in one video mirrored in the other.
            secondary.Items = new ObservableCollection<ILoopItem>(primary.Items.Select(item => item.Clone()));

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
