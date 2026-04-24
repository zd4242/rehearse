using LibVLCSharp.Shared;

namespace Rehearse.Services.Contracts;

public interface IVlcInitializationService
{
    Task InitializeAsync();
    Task<LibVLC> GetLibVlcAsync();
}