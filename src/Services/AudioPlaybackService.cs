using NAudio.Wave;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class AudioPlaybackService : IAudioPlaybackService, IDisposable
{
    private readonly ILoggingService _loggingService;
    private WaveOutEvent? _waveOutDevice;
    private AudioFileReader? _audioFileReader;

    private const string _metronomeTickPath = @"src\Assets\Perc_Teeth_hi.wav";

    private float _volume = .2f;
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
            _audioFileReader = new AudioFileReader(_metronomeTickPath)
            {
                Volume = _volume
            };

            _waveOutDevice = new WaveOutEvent();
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

    public async Task PlayMetronomeTicksAsync(int tickCount, int msDelayAfterTick)
    {
        if (_waveOutDevice != null && _audioFileReader != null)
        {
            for (var i = 0; i < tickCount; i++)
            {
                _waveOutDevice.Stop();
                _audioFileReader.Position = 0;
                _waveOutDevice.Play();

                await Task.Delay(msDelayAfterTick);
            }
        }
        else
        {
            _loggingService.Warning("Audio playback is not initialized. Cannot play tick.");
        }
    }
}