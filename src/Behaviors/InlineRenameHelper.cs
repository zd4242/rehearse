using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Rehearse.Core;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;

namespace Rehearse.Behaviors;

public class InlineRenameHelper
{
    private static readonly AttachedProperty<IDisposable?> _subscriptionProperty =
        AvaloniaProperty.RegisterAttached<InlineRenameHelper, TextBox, IDisposable?>("Subscription");

    public static readonly AttachedProperty<bool> EnableProperty =
        AvaloniaProperty.RegisterAttached<InlineRenameHelper, TextBox, bool>("Enable");

    public static readonly AttachedProperty<ICommand?> CommitCommandProperty =
        AvaloniaProperty.RegisterAttached<InlineRenameHelper, TextBox, ICommand?>("CommitCommand");

    public static readonly AttachedProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.RegisterAttached<InlineRenameHelper, TextBox, ICommand?>("CancelCommand");

    static InlineRenameHelper()
    {
        EnableProperty.Changed.AddClassHandler<TextBox>(OnEnableChanged);
    }

    public static bool GetEnable(TextBox obj) => obj.GetValue(EnableProperty);
    public static void SetEnable(TextBox obj, bool value) => obj.SetValue(EnableProperty, value);

    public static ICommand? GetCommitCommand(TextBox obj) => obj.GetValue(CommitCommandProperty);
    public static void SetCommitCommand(TextBox obj, ICommand? value) => obj.SetValue(CommitCommandProperty, value);

    public static ICommand? GetCancelCommand(TextBox obj) => obj.GetValue(CancelCommandProperty);
    public static void SetCancelCommand(TextBox obj, ICommand? value) => obj.SetValue(CancelCommandProperty, value);

    private static void OnEnableChanged(TextBox textBox, AvaloniaPropertyChangedEventArgs e)
    {
        textBox.GetValue(_subscriptionProperty)?.Dispose();
        textBox.SetValue(_subscriptionProperty, null);

        var isEnabled = e.NewValue is true;
        textBox.Classes.Set("inlineRename", isEnabled);

        if (!isEnabled)
            return;

        var d = new CompositeDisposable();

        TopLevel? activeTopLevel = null;

        void OnGlobalPointerPressed(object? sender, PointerPressedEventArgs evt)
        {
            // Walk the visual tree up from the pressed element to check if it's inside our TextBox
            Visual? current = evt.Source as Visual;
            while (current != null)
            {
                if (current == textBox) return;
                current = current.GetVisualParent();
            }
            if (textBox.DataContext is IInlineRenamable { IsRenaming: true })
                ExecuteCommand(textBox, textBox.GetValue(CommitCommandProperty));
        }

        // Register/unregister the global handler as the TextBox becomes visible/hidden
        d.Add(textBox.GetObservable(Visual.IsVisibleProperty)
            .Subscribe(visible =>
            {
                if (visible)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        textBox.Focus();
                        textBox.SelectAll();
                    }, DispatcherPriority.Input);

                    activeTopLevel = TopLevel.GetTopLevel(textBox);
                    activeTopLevel?.AddHandler(
                        InputElement.PointerPressedEvent,
                        OnGlobalPointerPressed,
                        RoutingStrategies.Tunnel);
                }
                else
                {
                    activeTopLevel?.RemoveHandler(InputElement.PointerPressedEvent, OnGlobalPointerPressed);
                    activeTopLevel = null;
                }
            }));

        void OnKeyDown(object? sender, KeyEventArgs evt)
        {
            if (evt.Key == Key.Enter)
            {
                evt.Handled = true;
                ExecuteCommand(textBox, textBox.GetValue(CommitCommandProperty));
            }
            else if (evt.Key == Key.Escape)
            {
                evt.Handled = true;
                ExecuteCommand(textBox, textBox.GetValue(CancelCommandProperty));
            }
        }

        void OnLostFocus(object? sender, RoutedEventArgs evt)
        {
            if (textBox.DataContext is IInlineRenamable { IsRenaming: true })
                ExecuteCommand(textBox, textBox.GetValue(CommitCommandProperty));
        }

        textBox.KeyDown += OnKeyDown;
        textBox.LostFocus += OnLostFocus;

        d.Add(Disposable.Create(() =>
        {
            textBox.KeyDown -= OnKeyDown;
            textBox.LostFocus -= OnLostFocus;
            activeTopLevel?.RemoveHandler(InputElement.PointerPressedEvent, OnGlobalPointerPressed);
        }));

        textBox.SetValue(_subscriptionProperty, d);
    }

    private static void ExecuteCommand(TextBox textBox, ICommand? command)
    {
        var param = textBox.DataContext;
        if (command?.CanExecute(param) == true)
            command.Execute(param);
    }
}
