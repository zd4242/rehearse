using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace SongLibrary.Services.Contracts;

public interface IImageStorageService
{
    Task<string> SaveImageAsync(byte[] imageData, string songId);
    Bitmap? LoadImage(string imagePath);
    void DeleteImage(string imagePath);
    string GenerateImagePath(string songId, string originalFileName);
}