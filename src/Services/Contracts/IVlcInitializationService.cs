using LibVLCSharp.Shared;

namespace Rehearse.Services.Contracts;

public interface IVlcInitializationService
{
    Task<LibVLC> GetLibVlcAsync();
}