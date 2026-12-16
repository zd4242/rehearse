using System.IO;
using System.Threading;
using NAudio.Wave;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class AudioPlaybackService : IAudioPlaybackService, IDisposable
{
    private readonly ILoggingService _loggingService;

    private WaveOutEvent? _waveOutNormal;
    private WaveOutEvent? _waveOutHigh;
    private MemoryStream? _normalStream;
    private MemoryStream? _highStream;
    private RawSourceWaveStream? _normalTickStream;
    private RawSourceWaveStream? _highTickStream;

    private const string _metronomeTickPath = "src/Assets/Perc_Teeth_hi.wav";
    private const float _pitchFactor = 1.3f;

    private float _volume = .2f;
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0f, 1.0f);
            if (_waveOutNormal != null) _waveOutNormal.Volume = _volume;
            if (_waveOutHigh != null)   _waveOutHigh.Volume   = _volume;
        }
    }

    public AudioPlaybackService(ILoggingService loggingService)
    {
        _loggingService = loggingService;

        try
        {
            using var reader = new AudioFileReader(Path.Combine(AppContext.BaseDirectory, _metronomeTickPath));
            var sampleRate = reader.WaveFormat.SampleRate;
            var channels   = reader.WaveFormat.Channels;

            var sampleCount = (int)(reader.Length / sizeof(float));
            var samples     = new float[sampleCount];
            var read        = reader.Read(samples, 0, sampleCount);

            var pcmBytes = new byte[read * sizeof(float)];
            Buffer.BlockCopy(samples, 0, pcmBytes, 0, pcmBytes.Length);

            var normalFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            var highFormat   = WaveFormat.CreateIeeeFloatWaveFormat((int)(sampleRate * _pitchFactor), channels);

            _normalStream     = new MemoryStream(pcmBytes, writable: false);
            _highStream       = new MemoryStream(pcmBytes, writable: false);
            _normalTickStream = new RawSourceWaveStream(_normalStream, normalFormat);
            _highTickStream   = new RawSourceWaveStream(_highStream,   highFormat);

            _waveOutNormal = new WaveOutEvent();
            _waveOutNormal.Init(_normalTickStream);
            _waveOutNormal.Volume = _volume;

            _waveOutHigh = new WaveOutEvent();
            _waveOutHigh.Init(_highTickStream);
            _waveOutHigh.Volume = _volume;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error initializing NAudio: {ex.Message}");
            DisposeAudio();
        }
    }

    public void Dispose()
    {
        DisposeAudio();
        _loggingService.Information("AudioPlaybackService Disposed.");
        GC.SuppressFinalize(this);
    }

    private void DisposeAudio()
    {
        _waveOutNormal?.Stop();
        _waveOutNormal?.Dispose();
        _waveOutNormal = null;

        _waveOutHigh?.Stop();
        _waveOutHigh?.Dispose();
        _waveOutHigh = null;

        _normalTickStream?.Dispose();
        _normalTickStream = null;
        _highTickStream?.Dispose();
        _highTickStream = null;

        _normalStream?.Dispose();
        _normalStream = null;
        _highStream?.Dispose();
        _highStream = null;
    }

    public async Task PlayMetronomeTicksAsync(
        int tickCount,
        int msDelayAfterTick,
        Action<int, int>? onTickFired = null,
        CancellationToken cancellationToken = default)
    {
        if (_waveOutNormal == null || _waveOutHigh == null)
        {
            _loggingService.Warning("Audio playback is not initialized. Cannot play tick.");
            return;
        }

        for (var i = 0; i < tickCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onTickFired?.Invoke(i, tickCount);
            PlayTick(isHighPitch: i == tickCount - 1);
            await Task.Delay(msDelayAfterTick, cancellationToken);
        }
    }

    private void PlayTick(bool isHighPitch)
    {
        if (isHighPitch)
        {
            _waveOutHigh!.Stop();
            _highTickStream!.Position = 0;
            _waveOutHigh.Play();
        }
        else
        {
            _waveOutNormal!.Stop();
            _normalTickStream!.Position = 0;
            _waveOutNormal.Play();
        }
    }
}
