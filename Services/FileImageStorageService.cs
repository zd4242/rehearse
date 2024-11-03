using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class FileImageStorageService : IImageStorageService
{
    private readonly string _imageStoragePath;
    private const string ImageFolderName = "Images";

    public FileImageStorageService()
    {
        // Create a subdirectory for images within the app's data directory
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SongLibrary"
        );
        
        _imageStoragePath = Path.Combine(appDataPath, ImageFolderName);
        Directory.CreateDirectory(_imageStoragePath);
    }

    public async Task<string> SaveImageAsync(byte[] imageData, string songId)
    {
        try
        {
            string imagePath = GenerateImagePath(songId, "image.jpg");
            await File.WriteAllBytesAsync(imagePath, imageData);
            return imagePath;
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed to save image: {ex.Message}", ex);
        }
    }

    public Bitmap? LoadImage(string imagePath)
    {
        try
        {
            if (!File.Exists(imagePath))
                return null;

            using var stream = File.OpenRead(imagePath);
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to load image: {ex.Message}");
            return null;
        }
    }

    public void DeleteImage(string imagePath)
    {
        if (File.Exists(imagePath))
        {
            try
            {
                File.Delete(imagePath);
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to delete image: {ex.Message}", ex);
            }
        }
    }

    public string GenerateImagePath(string songId, string originalFileName)
    {
        string extension = Path.GetExtension(originalFileName);
        string fileName = $"{songId}_{DateTime.Now.Ticks}{extension}";
        return Path.Combine(_imageStoragePath, fileName);
    }
}