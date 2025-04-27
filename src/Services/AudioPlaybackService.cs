using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class AudioPlaybackService : IAudioPlaybackService
{
    private readonly ILoggingService _loggingService;

    public AudioPlaybackService(ILoggingService loggingService)
    {
        _loggingService = loggingService;

        // TODO: Initialize audio playback resources (e.g., load sound files)
        _loggingService.Information("AudioPlaybackService Initialized (Placeholder).");
    }

    public async Task PlayMetronomeTickAsync()
    {
        // TODO: Implement actual sound playback using an audio library like NAudio
        _loggingService.Debug("Playing Metronome Tick (Placeholder)...");

        // Simulate a short delay as if playing a sound
        await Task.Delay(50); // Placeholder delay
    }

    // Placeholder for potential resource cleanup if needed
    public void Dispose()
    {
        // TODO: Dispose of any audio resources if necessary
        _loggingService.Information("AudioPlaybackService Disposed (Placeholder).");
    }
}