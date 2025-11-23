using System.Reactive.Disposables;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Interactivity;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class HotkeyService : IHotkeyService
{
    private readonly Dictionary<KeyGesture, List<ICommand>> _registrations = [];
    private TopLevel? _topLevel;

    private HashSet<KeyGesture> ValidSingleKeyHotkeys { get; } = [
        new KeyGesture(Key.Escape)
    ];

    public void SetTopLevel(TopLevel topLevel)
    {
        // If there is somehow an existing `_topLevel`, remove the handler 
        _topLevel?.RemoveHandler(InputElement.KeyDownEvent, OnPreviewKeyDown);

        _topLevel = topLevel;

        // Use Tunnel (Preview) to catch keys before TextBoxes/WebViews eat them.
        _topLevel.AddHandler(InputElement.KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    public IDisposable Register(KeyGesture gesture, ICommand command)
    {
        if (!_registrations.ContainsKey(gesture))
        {
            _registrations[gesture] = [];
        }

        _registrations[gesture].Add(command);

        return Disposable.Create(() =>
        {
            if (_registrations.TryGetValue(gesture, out var commands))
            {
                commands.Remove(command);
                if (commands.Count == 0)
                {
                    _registrations.Remove(gesture);
                }
            }
        });
    }

    public IDisposable Register(IEnumerable<KeyGesture> gestures, ICommand command)
    {
        var disposables = new CompositeDisposable();

        foreach (var gesture in gestures)
        {
            disposables.Add(Register(gesture, command));
        }

        return disposables;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_topLevel == null)
            return;

        // Check against all registered gestures
        foreach (var registration in _registrations)
        {
            if (registration.Key.Matches(e))
            {
                // Don't fire single-key shortcuts if the user is typing in a TextBox.
                if (!ValidSingleKeyHotkeys.Contains(registration.Key) && IsTypingInInputControl() && !IsModifierKeyPressed(e))
                {
                    continue;
                }

                // Execute the most recently added command (allows nested elements to override parents)
                var cmd = registration.Value.LastOrDefault();

                if (cmd != null && cmd.CanExecute(null))
                {
                    cmd.Execute(null);
                    e.Handled = true; // Stop other controls from processing this
                    return;
                }
            }
        }
    }

    private static bool IsModifierKeyPressed(KeyEventArgs e) =>
        e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
        e.KeyModifiers.HasFlag(KeyModifiers.Alt);

    private bool IsTypingInInputControl()
    {
        var focused = _topLevel?.FocusManager?.GetFocusedElement();
        return focused is TextBox || focused is AutoCompleteBox; // TODO: CHECK HOW THIS WORKS WITH WEBVIEW?
    }
}