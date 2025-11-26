using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class VlcInitializationService : IVlcInitializationService
{
    private readonly Task _initializationTask = Task.Run(() =>
    {
        LibVLCSharp.Shared.Core.Initialize();
    });
    
    public Task InitializeAsync()
    {
        return _initializationTask;
    }
}