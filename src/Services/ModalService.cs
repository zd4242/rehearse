using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Services.Contracts;
using System.Reactive;
using System.Reactive.Subjects;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.ApplicationLifetimes;
using Rehearse.Core;

namespace Rehearse.Services;

public class ModalService(ILoggingService loggingService) : ReactiveObject, IModalService
{
    private readonly Subject<object> _showModalSubject = new();
    public IObservable<object> ShowModalObservable => _showModalSubject;

    private readonly Subject<Unit> _closeModalSubject = new();
    public IObservable<Unit> CloseModalObservable => _closeModalSubject;

    private IInputElement? _elementToRestoreFocusTo = null;

    [Reactive] public bool IsModalOpen { get; private set; }

    public void ShowModal(ViewModelBase modalViewModel)
    {
        if (IsModalOpen)
        {
            loggingService.Error("Trying to open a new modal when one is already open.");
            return;
        }

        _elementToRestoreFocusTo = null;

        var lifetime = GetDesktopLifetime();
        if (lifetime?.MainWindow?.FocusManager != null)
        {
            _elementToRestoreFocusTo = lifetime.MainWindow.FocusManager.GetFocusedElement();
        }

        _showModalSubject.OnNext(modalViewModel);
        IsModalOpen = true;
    }

    public void CloseModal()
    {
        if (IsModalOpen)
        {
            var lifetime = GetDesktopLifetime();
            if (_elementToRestoreFocusTo is Control controlToRestore && controlToRestore.IsAttachedToVisualTree() && controlToRestore.Focusable)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    controlToRestore.Focus(NavigationMethod.Unspecified);
                }, DispatcherPriority.Input);
            }
            else
            {
                loggingService.Warning($"Couldn't restore focus in {nameof(ModalService)}.");
            }


            _closeModalSubject.OnNext(Unit.Default);
            IsModalOpen = false;
            _elementToRestoreFocusTo = null;
        }
    }

    private static IClassicDesktopStyleApplicationLifetime? GetDesktopLifetime()
    {
        return Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
    }
}