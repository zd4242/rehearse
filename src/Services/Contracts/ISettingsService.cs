using Rehearse.Models;

namespace Rehearse.Services.Contracts;

public interface ISettingsService
{
    AppSettings Current { get; }
    IObservable<AppSettings> SettingsChanged { get; }
    void Update(Action<AppSettings> mutate);
    Task LoadAsync();

    /// <summary>Waits for any save in flight, for the moments before the app exits.</summary>
    void FlushSynchronously();
}
