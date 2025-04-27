namespace SongLibrary.Services.Contracts;

public interface IAudioPlaybackService
{
    Task PlayMetronomeTicksAsync(int tickCount, int msDelayAfterTick);
}