using System.IO;
using System.Reactive.Subjects;
using System.Text.Json;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class JsonSettingsService : ISettingsService
{
    private const string _appDataFolderName = "Rehearse";
    private const string _saveFileName = "settings.json";

    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly BehaviorSubject<AppSettings> _settingsSubject;

    public AppSettings Current => _settingsSubject.Value;
    public IObservable<AppSettings> SettingsChanged => _settingsSubject;

    public JsonSettingsService()
    {
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _appDataFolderName
        );

        Directory.CreateDirectory(appDataPath);

        _filePath = Path.Combine(appDataPath, _saveFileName);
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        _settingsSubject = new BehaviorSubject<AppSettings>(new AppSettings());
    }

    public async Task LoadAsync()
    {
        if (!File.Exists(_filePath))
            return;

        try
        {
            using var stream = File.OpenRead(_filePath);
            var settings = await JsonSerializer.DeserializeAsync<AppSettings>(stream, _jsonOptions).ConfigureAwait(false);
            if (settings is not null)
                _settingsSubject.OnNext(settings);
        }
        catch
        {
            // If deserialization fails, fall back to defaults silently
        }
    }

    public void Update(Action<AppSettings> mutate)
    {
        var settings = _settingsSubject.Value;
        mutate(settings);
        _settingsSubject.OnNext(settings);
        _ = SaveAsync(settings);
    }

    private async Task SaveAsync(AppSettings settings)
    {
        try
        {
            using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, settings, _jsonOptions).ConfigureAwait(false);
        }
        catch { }
    }
}
