using System.Threading;

namespace Rehearse.Services.Contracts;

public interface IAudioPlaybackService
{
    Task PlayMetronomeTicksAsync(
        int tickCount,
        int msDelayAfterTick,
        Action<int, int>? onTickFired = null,
        CancellationToken cancellationToken = default);
}