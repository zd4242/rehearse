using Avalonia.Media.Imaging;
using System.Threading;

namespace Rehearse.Services.Contracts;

public interface IVideoThumbnailService
{
    Task<Bitmap?> GetLocalThumbnailAsync(
        Guid videoId,
        string videoPath,
        TimeSpan position,
        CancellationToken cancellationToken = default);

    void DeleteCachedThumbnail(Guid videoId);
    void ClearAllCache();
}
