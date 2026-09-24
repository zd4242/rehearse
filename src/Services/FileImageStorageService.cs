using System.IO;
using Avalonia.Media.Imaging;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class FileImageStorageService : IImageStorageService
{
    private readonly string _imageStorageDirectoryPath;
    private readonly ILoggingService _loggingService;
    private const string _appDataFolderName = "Rehearse";
    private const string _imageFolderName = "Images";

    // Every stored image arrives as PNG: the clipboard paste path requests PNG bytes.
    private const string _imageFileExtension = "png";

    public FileImageStorageService(ILoggingService loggingService)
    {
        _loggingService = loggingService;

        // Create a subdirectory for images within the app's data directory
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName
        );

        _imageStorageDirectoryPath = Path.Combine(appDataPath, _imageFolderName);
        Directory.CreateDirectory(_imageStorageDirectoryPath);
    }

    public Task SaveImageAsync(byte[] imageData, Guid imageId)
    {
        return File.WriteAllBytesAsync(GetImagePath(imageId), imageData);
    }

    public Bitmap? LoadImage(Guid imageId)
    {
        try
        {
            var imagePath = GetImagePath(imageId);

            if (!File.Exists(imagePath))
                return null;

            using var stream = File.OpenRead(imagePath);
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to load image {imageId}", ex);
            return null;
        }
    }

    public void DeleteImage(Guid imageId)
    {
        var imagePath = GetImagePath(imageId);

        if (File.Exists(imagePath))
            File.Delete(imagePath);
    }

    public string GetImagePath(Guid imageId)
    {
        return Path.Combine(_imageStorageDirectoryPath, $"{imageId}.{_imageFileExtension}");
    }

    public bool ImageExists(Guid imageId)
    {
        return File.Exists(GetImagePath(imageId));
    }
}
