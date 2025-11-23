using System.Windows.Input;
using Avalonia.Input;
using Rehearse.Core.Input;

namespace Rehearse.Services.Contracts;

public interface IHotkeyService
{
    IDisposable RegisterKey(KeyGesture gesture, ICommand command);
    IDisposable RegisterKeys(IEnumerable<KeyGesture> gestures, ICommand command);
    IDisposable RegisterMouse(MouseGesture gesture, ICommand command);
}