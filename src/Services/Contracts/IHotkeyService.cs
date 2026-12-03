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

    /// <summary>
    /// Restricts hotkey resolution to registrations matching <paramref name="scope"/> until the
    /// returned token is disposed. Used by overlay pages (e.g. Settings) so hidden pages underneath
    /// cannot intercept input while the overlay is open.
    /// </summary>
    IDisposable PushExclusiveScope(object scope);

    IDisposable RegisterKey(KeyGesture gesture, ICommand command, object? scope = null);
    IDisposable RegisterKeys(IEnumerable<KeyGesture> gestures, ICommand command, object? scope = null);
    IDisposable RegisterMouse(MouseGesture gesture, ICommand command, object? scope = null);
}
