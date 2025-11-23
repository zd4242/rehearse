using System.Windows.Input;
using Avalonia.Input;

namespace Rehearse.Services.Contracts;

public interface IHotkeyService
{
    // Returns a disposable so ViewModels can auto-unregister when they deactivate
    IDisposable Register(KeyGesture gesture, ICommand command);
}