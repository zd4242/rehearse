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
            _libVlc = new LibVLC();
        });
    }

    public Task InitializeAsync() => _initializationTask;

    public async Task<LibVLC> GetLibVlcAsync()
    {
        await _initializationTask;
        return _libVlc!;
    }

    public void Dispose() => _libVlc?.Dispose();
}
