using Avalonia.Media.Imaging;

namespace Rehearse.Services.Contracts;

public interface IImageStorageService
{
    Task SaveImageAsync(byte[] imageData, Guid imageId);
    Task SaveImageAsync(Bitmap bitmap, Guid imageId);
    Bitmap? LoadImage(Guid imageId);
    void DeleteImage(Guid imageId);

    /// <summary>
    /// Where the image is stored, resolved without touching the file system so a path comes
    /// back whether or not the file is there. Pair with <see cref="ImageExists"/>.
    /// </summary>
    string GetImagePath(Guid imageId);

    bool ImageExists(Guid imageId);
}
