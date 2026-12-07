using System.Reactive.Disposables;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Interactivity;
using Rehearse.Core.Input;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class HotkeyService : IHotkeyService
{
    private sealed record Registration(ICommand Command, object? Scope);

    private readonly Dictionary<KeyGesture, List<Registration>> _keyRegistrations = [];
    private readonly Dictionary<MouseGesture, List<Registration>> _mouseRegistrations = [];
    private readonly HashSet<Key> _heldKeys = [];
    private readonly List<object> _exclusiveScopes = [];

    private TopLevel? _topLevel;

    public object? ActiveScope { get; set; }

    public IDisposable PushExclusiveScope(object scope)
    {
        _exclusiveScopes.Add(scope);
        return Disposable.Create(() => _exclusiveScopes.Remove(scope));
    }

    private HashSet<KeyGesture> ValidSingleKeyHotkeys { get; } = [
        new(Key.Escape)
    ];

    // Standard text-editing shortcuts that a focused text input handles natively.
    private HashSet<KeyGesture> TextEditingHotkeys { get; } = [
        new(Key.V, KeyModifiers.Control),
        new(Key.C, KeyModifiers.Control),
        new(Key.X, KeyModifiers.Control),
        new(Key.A, KeyModifiers.Control),
        new(Key.Z, KeyModifiers.Control),
        new(Key.Y, KeyModifiers.Control),
        new(Key.Z, KeyModifiers.Control | KeyModifiers.Shift)
    ];

    public void SetTopLevel(TopLevel topLevel)
    {
        if (_topLevel != null)
        {
            _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnPreviewKeyDown);
            _topLevel.RemoveHandler(InputElement.KeyUpEvent, OnPreviewKeyUp);
            _topLevel.RemoveHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed);
        }

        _topLevel = topLevel;
        _heldKeys.Clear();

        // Listen to both Keyboard and Mouse via Tunneling
        _topLevel.AddHandler(InputElement.KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.KeyUpEvent, OnPreviewKeyUp, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
    }

    public IDisposable RegisterKey(KeyGesture gesture, ICommand command, object? scope = null) =>
        Register(_keyRegistrations, gesture, command, scope);

    public IDisposable RegisterKeys(IEnumerable<KeyGesture> gestures, ICommand command, object? scope = null)
    {
        var disposables = new CompositeDisposable();

        foreach (var gesture in gestures)
        {
            disposables.Add(RegisterKey(gesture, command, scope));
        }

        return disposables;
    }

    public IDisposable RegisterMouse(MouseGesture gesture, ICommand command, object? scope = null) =>
        Register(_mouseRegistrations, gesture, command, scope);

    private static IDisposable Register<TGesture>(
        Dictionary<TGesture, List<Registration>> registrations,
        TGesture gesture,
        ICommand command,
        object? scope)
        where TGesture : notnull
    {
        var registration = new Registration(command, scope);

        if (!registrations.TryGetValue(gesture, out var forGesture))
        {
            forGesture = [];
            registrations[gesture] = forGesture;
        }

        forGesture.Add(registration);

        return Disposable.Create(() =>
        {
            if (!registrations.TryGetValue(gesture, out var current))
                return;

            current.Remove(registration);
            if (current.Count == 0)
                registrations.Remove(gesture);
        });
    }

    public ICommand? ResolveKeyCommand(KeyGesture gesture) =>
        _keyRegistrations.TryGetValue(gesture, out var registrations)
            ? ResolveCommand(registrations)
            : null;

    public ICommand? ResolveMouseCommand(MouseGesture gesture) =>
        _mouseRegistrations.TryGetValue(gesture, out var registrations)
            ? ResolveCommand(registrations)
            : null;

    /// <summary>
    /// Containers stay activated once shown — an unselected song tab is only hidden, never
    /// unloaded — so its registrations outlive its visibility. Preferring the active scope is what
    /// keeps a shared gesture with the tab the user is looking at. Falling back to the most recent
    /// registration leaves gestures the front tab doesn't claim reaching whoever registered last,
    /// so e.g. play/pause still works from the tablature tab.
    /// </summary>
    private ICommand? ResolveCommand(List<Registration> registrations)
    {
        if (_exclusiveScopes.Count > 0)
        {
            var exclusiveScope = _exclusiveScopes[^1];
            return registrations.LastOrDefault(r => ReferenceEquals(r.Scope, exclusiveScope))?.Command;
        }

        return (registrations.LastOrDefault(r => r.Scope != null && ReferenceEquals(r.Scope, ActiveScope))
            ?? registrations.LastOrDefault())?.Command;
    }

    private void OnPreviewKeyUp(object? sender, KeyEventArgs e)
    {
        _heldKeys.Remove(e.Key);

        // ButtonBase responds to Space (and Enter) on KeyUp — mark KeyUp handled for any
        // registered hotkey so focused buttons don't fire a second time on release.
        foreach (var registration in _keyRegistrations)
        {
            if (registration.Key.Matches(e) && ResolveCommand(registration.Value) != null)
            {
                e.Handled = true;
                return;
            }
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_topLevel == null)
            return;

        bool isRepeat = !_heldKeys.Add(e.Key);

        foreach (var registration in _keyRegistrations)
        {
            if (!registration.Key.Matches(e))
                continue;

            // Don't fire single-key shortcuts if the user is typing in a TextBox.
            if (!ValidSingleKeyHotkeys.Contains(registration.Key) && IsTypingInInputControl() && !IsModifierKeyPressed(e))
                continue;

            if (TextEditingHotkeys.Contains(registration.Key) && IsTypingInInputControl())
                continue;

            var cmd = ResolveCommand(registration.Value);
            if (cmd == null)
                continue;

            // Always mark handled — even on repeats — so focused buttons don't enter pressed state.
            e.Handled = true;

            if (isRepeat) // Prevent repeated triggering from holding keys
                return;

            if (!cmd.CanExecute(null))
                return;

            cmd.Execute(null);
            return;
        }
    }

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_mouseRegistrations.Count == 0)
            return;

        foreach (var registration in _mouseRegistrations)
        {
            if (!registration.Key.Matches(e))
                continue;

            var cmd = ResolveCommand(registration.Value);
            if (cmd == null || !cmd.CanExecute(null))
                continue;

            cmd.Execute(null);
            e.Handled = true; // Prevents WebView/Controls from reacting
            return;
        }
    }

    private static bool IsModifierKeyPressed(KeyEventArgs e) =>
        e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
        e.KeyModifiers.HasFlag(KeyModifiers.Alt);

    private bool IsTypingInInputControl()
    {
        var focused = _topLevel?.FocusManager?.GetFocusedElement();
        return focused is TextBox or AutoCompleteBox;
    }
}
