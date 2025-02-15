using ReactiveUI;
using SongLibrary.Services.Contracts;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace SongLibrary.Services;

public class ModalService : ReactiveObject, IModalService
{
    private readonly Subject<object> _showModalSubject = new();
    public IObservable<object> ShowModalObservable => _showModalSubject;

    private readonly Subject<Unit> _closeModalSubject = new();
    public IObservable<Unit> CloseModalObservable => _closeModalSubject;

    private bool _isModalOpen;
    public bool IsModalOpen
    {
        get => _isModalOpen;
        private set => this.RaiseAndSetIfChanged(ref _isModalOpen, value);
    }

    private readonly Subject<bool> _isModalOpenChangedSubject = new Subject<bool>();
    public IObservable<bool> IsModalOpenChanged => _isModalOpenChangedSubject.AsObservable();

    public void ShowModal(object viewModel)
    {
        _showModalSubject.OnNext(viewModel);
        IsModalOpen = true;
        _isModalOpenChangedSubject.OnNext(true);
    }

    public void CloseModal()
    {
        _closeModalSubject.OnNext(Unit.Default);
        IsModalOpen = false;
        _isModalOpenChangedSubject.OnNext(false);
    }
}