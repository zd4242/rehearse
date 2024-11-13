using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class FileImageStorageService : IImageStorageService
{
    private readonly string _imageStorageDirectoryPath;
    private readonly INotificationService _notificationService;
    private const string AppDataFolderName = "SongLibrary";
    private const string ImageFolderName = "Images";

    public FileImageStorageService(INotificationService notificationService)
    {
        _notificationService = notificationService;

        // Create a subdirectory for images within the app's data directory
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDataFolderName
        );

        _imageStorageDirectoryPath = Path.Combine(appDataPath, ImageFolderName);
        Directory.CreateDirectory(_imageStorageDirectoryPath);
    }

    public async Task SaveImageAsync(Bitmap bitmap, Guid imageId, string fileTypeExtension)
    {
        using (var memoryStream = new MemoryStream())
        {
            bitmap.Save(memoryStream);

            await SaveImageAsync(memoryStream.ToArray(), imageId, fileTypeExtension);
        }
    }

    public async Task SaveImageAsync(byte[] imageData, Guid imageId, string fileTypeExtension)
    {
        try
        {
            await File.WriteAllBytesAsync(GetImagePath(imageId, fileTypeExtension), imageData);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to save image with ID {imageId} - {ex.Message}");
            throw new Exception($"Failed to save image with ID {imageId} - {ex.Message}", ex);
        }
    }

    public Bitmap? LoadImage(Guid imageId, string fileTypeExtension)
    {
        try
        {
            var imagePath = GetImagePath(imageId, fileTypeExtension);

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

    public void DeleteImage(Guid imageId, string fileTypeExtension)
    {
        // currently don't want to unintentionally permanently delete data during development
        throw new NotImplementedException();

        var imagePath = GetImagePath(imageId, fileTypeExtension);

        if (File.Exists(imagePath))
        {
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
    }

    private string GetImagePath(Guid imageId, string fileTypeExtension)
    {
        return Path.Combine(_imageStorageDirectoryPath, $"{imageId}.{fileTypeExtension}");
    }
}