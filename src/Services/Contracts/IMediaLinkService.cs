using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Services.Contracts;

public interface IMediaLinkService
{
    void WireLinkedPairs(IEnumerable<Song> songs);
    void Link(VideoMediaBase primary, VideoMediaBase secondary);
    void Unlink(VideoMediaBase media, Song song);
    VideoMediaBase? GetLinkedMedia(VideoMediaBase media, Song song);
}
