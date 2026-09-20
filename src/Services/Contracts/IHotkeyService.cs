using System.Windows.Input;
using Avalonia.Input;
using Rehearse.Core.Input;

namespace Rehearse.Services.Contracts;

public interface IHotkeyService
{
    /// <summary>
    /// Identity token for the container currently in front — the selected song tab's view model.
    /// A gesture registered against it beats any other registration of the same gesture.
    /// </summary>
    object? ActiveScope { get; set; }

    IDisposable RegisterKey(KeyGesture gesture, ICommand command, object? scope = null);
    IDisposable RegisterKeys(IEnumerable<KeyGesture> gestures, ICommand command, object? scope = null);
    IDisposable RegisterMouse(MouseGesture gesture, ICommand command, object? scope = null);
}
