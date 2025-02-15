using System.Reactive;

namespace SongLibrary.Services.Contracts;

public interface IModalService
{
    void ShowModal(object viewModel);
    void CloseModal();
    bool IsModalOpen { get; }
    IObservable<object> ShowModalObservable { get; }
    IObservable<Unit> CloseModalObservable { get; }
}