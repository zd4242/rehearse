using System.Reactive;
using SongLibrary.Core;

namespace SongLibrary.Services.Contracts;

public interface IModalService
{
    void ShowModal(ViewModelBase viewModel);
    void CloseModal();
    bool IsModalOpen { get; }
    IObservable<object> ShowModalObservable { get; }
    IObservable<Unit> CloseModalObservable { get; }
}