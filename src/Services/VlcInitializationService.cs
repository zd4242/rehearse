using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class VlcInitializationService : IVlcInitializationService
{
    private readonly Task _initializationTask;

    public VlcInitializationService()
    {
        // Start initialization immediately on a background thread when this service is created.
        _initializationTask = Task.Run(() =>
        {
            LibVLCSharp.Shared.Core.Initialize();
        });
    }

    public Task InitializeAsync()
    {
        /* If initialization is already done, this returns immediately.
        If it's still running (e.g. app just started), we await it. */
        
        return _initializationTask;
    }
}