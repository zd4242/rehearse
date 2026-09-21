using System.IO;
using Avalonia.Media.Imaging;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class FileImageStorageService : IImageStorageService
{
    private readonly string _imageStorageDirectoryPath;
    private readonly INotificationService _notificationService;
    private const string _appDataFolderName = "Rehearse";
    private const string _imageFolderName = "Images";

    // Every stored image arrives as PNG: the clipboard paste path requests PNG bytes, and
    // Avalonia's Bitmap.Save encodes PNG.
    private const string _imageFileExtension = "png";

    public FileImageStorageService(INotificationService notificationService)
    {
        _notificationService = notificationService;

        // Create a subdirectory for images within the app's data directory
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName
        );

        _imageStorageDirectoryPath = Path.Combine(appDataPath, _imageFolderName);
        Directory.CreateDirectory(_imageStorageDirectoryPath);
    }

    public async Task SaveImageAsync(Bitmap bitmap, Guid imageId)
    {
        using var memoryStream = new MemoryStream();
        bitmap.Save(memoryStream);

        await SaveImageAsync(memoryStream.ToArray(), imageId);
    }

    public async Task SaveImageAsync(byte[] imageData, Guid imageId)
    {
        try
        {
            await File.WriteAllBytesAsync(GetImagePath(imageId), imageData);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to save image with ID {imageId} - {ex.Message}");
            throw new Exception($"Failed to save image with ID {imageId} - {ex.Message}", ex);
        }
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
            _notificationService.ShowError($"Failed to load image: {ex.Message}");
            return null;
        }
    }

    public void DeleteImage(Guid imageId)
    {
        var imagePath = GetImagePath(imageId);

        if (!File.Exists(imagePath))
            return;

        try
        {
            File.Delete(imagePath);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to delete image: {ex.Message}");
            throw new Exception($"Failed to delete image: {ex.Message}", ex);
        }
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
