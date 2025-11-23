using System.Reactive.Disposables;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Interactivity;
using Rehearse.Core.Input;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class HotkeyService : IHotkeyService
{
    private readonly Dictionary<KeyGesture, List<ICommand>> _keyRegistrations = [];
    private readonly Dictionary<MouseGesture, List<ICommand>> _mouseRegistrations = new();

    private TopLevel? _topLevel;

    private HashSet<KeyGesture> ValidSingleKeyHotkeys { get; } = [
        new KeyGesture(Key.Escape)
    ];

    public void SetTopLevel(TopLevel topLevel)
    {
        if (_topLevel != null)
        {
            _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnPreviewKeyDown);
            _topLevel.RemoveHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed);
        }

        _topLevel = topLevel;

        // Listen to both Keyboard and Mouse via Tunneling
        _topLevel.AddHandler(InputElement.KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
    }

    public IDisposable RegisterKey(KeyGesture gesture, ICommand command)
    {
        if (!_keyRegistrations.ContainsKey(gesture))
        {
            _keyRegistrations[gesture] = [];
        }

        _keyRegistrations[gesture].Add(command);

        return Disposable.Create(() =>
        {
            if (_keyRegistrations.TryGetValue(gesture, out var commands))
            {
                commands.Remove(command);
                if (commands.Count == 0)
                {
                    _keyRegistrations.Remove(gesture);
                }
            }
        });
    }

    public IDisposable RegisterKeys(IEnumerable<KeyGesture> gestures, ICommand command)
    {
        var disposables = new CompositeDisposable();

        foreach (var gesture in gestures)
        {
            disposables.Add(RegisterKey(gesture, command));
        }

        return disposables;
    }

    public IDisposable RegisterMouse(MouseGesture gesture, ICommand command)
    {
        if (!_mouseRegistrations.ContainsKey(gesture))
        {
            _mouseRegistrations[gesture] = [];
        }

        _mouseRegistrations[gesture].Add(command);

        return Disposable.Create(() =>
        {
            if (_mouseRegistrations.TryGetValue(gesture, out var list))
            {
                list.Remove(command);
                if (list.Count == 0)
                {
                    _mouseRegistrations.Remove(gesture);
                }
            }
        });
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_topLevel == null)
            return;

        // Check against all registered gestures
        foreach (var registration in _keyRegistrations)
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

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_mouseRegistrations.Count == 0) return;

        foreach (var registration in _mouseRegistrations)
        {
            if (registration.Key.Matches(e))
            {
                var cmd = registration.Value.LastOrDefault();
                if (cmd != null && cmd.CanExecute(null))
                {
                    cmd.Execute(null);
                    e.Handled = true; // Prevents WebView/Controls from reacting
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