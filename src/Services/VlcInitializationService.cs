using LibVLCSharp.Shared;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class VlcInitializationService : IVlcInitializationService, IDisposable
{
    private LibVLC? _libVlc;
    private readonly Task _initializationTask;

    public VlcInitializationService()
    {
        _initializationTask = Task.Run(() =>
        {
            LibVLCSharp.Shared.Core.Initialize();
            // Lower than VLC's 1000ms default to minimize audio flush/silence on rate changes and seeks.
            _libVlc = new LibVLC("--file-caching=100");
        });
    }

    public async Task<LibVLC> GetLibVlcAsync()
    {
        await _initializationTask;
        return _libVlc!;
    }

    public void Dispose() => _libVlc?.Dispose();
}
