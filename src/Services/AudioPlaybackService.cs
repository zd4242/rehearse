using NAudio.Wave;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class AudioPlaybackService : IAudioPlaybackService, IDisposable
{
    private readonly ILoggingService _loggingService;
    private WaveOutEvent? _waveOutDevice;
    private AudioFileReader? _audioFileReader;

    private const string MetronomeTickPath = @"src\Assets\Perc_Teeth_hi.wav";

    private float _volume = .3f;
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0f, 1.0f);
            if (_audioFileReader != null)
            {
                _audioFileReader.Volume = _volume;
            }
        }
    }

    public AudioPlaybackService(ILoggingService loggingService)
    {
        _loggingService = loggingService;

        try
        {
            _waveOutDevice = new WaveOutEvent();
            _audioFileReader = new AudioFileReader(MetronomeTickPath);
            _audioFileReader.Volume = _volume;
            _waveOutDevice.Init(_audioFileReader);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error initializing NAudio: {ex.Message}");
            _waveOutDevice?.Dispose();
            _audioFileReader?.Dispose();
            _waveOutDevice = null;
            _audioFileReader = null;
        }
    }


    public Task PlayMetronomeTickAsync()
    {
        if (_waveOutDevice != null && _audioFileReader != null)
        {
            _waveOutDevice.Stop();
            _audioFileReader.Position = 0;
            _waveOutDevice.Play();
        }
        else
        {
            _loggingService.Warning("Audio playback is not initialized. Cannot play tick.");
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _waveOutDevice?.Stop();
        _audioFileReader?.Dispose();
        _audioFileReader = null;
        _waveOutDevice?.Dispose();
        _waveOutDevice = null;
        _loggingService.Information("AudioPlaybackService Disposed.");
        GC.SuppressFinalize(this);
    }
}