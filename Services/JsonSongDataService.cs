using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class JsonSongDataService : ISongDataService
{
    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private const string AppDataFolderName = "SongLibrary";
    private const string SaveFileName = "songs.json";

    public JsonSongDataService(INotificationService notificationService, ILoggingService loggingService)
    {
        // Store in user's AppData folder
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDataFolderName
        );
        
        // Create directory if it doesn't exist
        Directory.CreateDirectory(appDataPath);
        
        _filePath = Path.Combine(appDataPath, SaveFileName);
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        _notificationService = notificationService;
        _loggingService = loggingService;
    }

    public async Task<IEnumerable<Song>> LoadSongsAsync()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new List<Song>();
            }

            using var stream = File.OpenRead(_filePath);
            var songs = await JsonSerializer.DeserializeAsync<List<Song>>(stream, _jsonOptions)
                   ?? new List<Song>();

            _notificationService.ShowInformation($"Loaded {songs.Count} songs.");

            return songs;
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error loading songs: {ex.Message}");
            return new List<Song>();
        }
    }

    public async Task SaveSongsAsync(IEnumerable<Song> songs)
    {
        try
        {
            using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, songs, _jsonOptions);

            _notificationService.ShowInformation($"Saved {songs.Count()} songs.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error saving songs: {ex.Message}");
            throw; 
        }
    }
}