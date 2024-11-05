using System;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace SongLibrary.Services.Contracts;

public interface IImageStorageService
{
    Task SaveImageAsync(byte[] imageData, Guid imageId, string fileTypeExtension);
    Task SaveImageAsync(Bitmap bitmap, Guid imageId, string fileTypeExtension);
    Bitmap? LoadImage(Guid imageId, string fileTypeExtension);
    void DeleteImage(Guid imageId, string fileTypeExtension);
}