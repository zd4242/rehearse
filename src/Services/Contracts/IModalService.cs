using System.Reactive;

namespace SongLibrary.Services.Contracts;

public interface IModalService
{
    void ShowModal(object viewModel); // Changed to take object ViewModel
    void CloseModal();
    bool IsModalOpen { get; }  // Add property to track modal state
    IObservable<object> ShowModalObservable { get; }
    IObservable<Unit> CloseModalObservable { get; }
    IObservable<bool> IsModalOpenChanged { get; }  // Add observable property to track modal state changes
}