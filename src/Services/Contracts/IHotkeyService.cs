using System.Windows.Input;
using Avalonia.Input;

namespace Rehearse.Services.Contracts;

public interface IHotkeyService
{
    
    /// <summary>
    /// Register a key gesture to a command
    /// </summary>
    /// <returns>A disposable that the caller can unsubscribe from</returns>
    IDisposable Register(KeyGesture gesture, ICommand command);

    /// <summary>
    /// Register multiple key gestures to the same command
    /// </summary>
    /// <returns>A disposable that the caller can unsubscribe from</returns>
    IDisposable Register(IEnumerable<KeyGesture> gestures, ICommand command);
}