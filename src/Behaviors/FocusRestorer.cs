using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;

namespace SongLibrary.Behaviors;

public class FocusRestorer
{
    static FocusRestorer()
    {
        RestoreFocusAfterCommandProperty.Changed.AddClassHandler<Interactive>(OnRestoreFocusAfterCommandChanged);
    }

    // Stores the main subscription for observing command changes and IsExecuting
    private static readonly AttachedProperty<IDisposable?> ActiveSubscriptionProperty =
        AvaloniaProperty.RegisterAttached<FocusRestorer, Interactive, IDisposable?>("ActiveSubscription");

    public static readonly AttachedProperty<bool> RestoreFocusAfterCommandProperty =
        AvaloniaProperty.RegisterAttached<FocusRestorer, Interactive, bool>(
            "RestoreFocusAfterCommand",
            defaultValue: false,
            inherits: true
        );

    public static bool GetRestoreFocusAfterCommand(Interactive obj) =>
        obj.GetValue(RestoreFocusAfterCommandProperty);

    public static void SetRestoreFocusAfterCommand(Interactive obj, bool value) =>
        obj.SetValue(RestoreFocusAfterCommandProperty, value);

    public static void OnRestoreFocusAfterCommandChanged(AvaloniaObject d, AvaloniaPropertyChangedEventArgs e)
    {
        if (d is not ICommandSource commandSource || d is not InputElement inputElement)
        {
            return;
        }

        // Clear previous subscription if any
        var oldSubscription = inputElement.GetValue(ActiveSubscriptionProperty);
        oldSubscription?.Dispose();
        inputElement.SetValue(ActiveSubscriptionProperty, null);

        if ((bool?)e.NewValue == true)
        {
            var disposables = new CompositeDisposable();

            GetCommandObservable(commandSource, d)
                ?.Select(cmd => cmd as IReactiveCommand) // We only care about IReactiveCommand
                .Subscribe(reactiveCommand => HandleReactiveCommandChanged(reactiveCommand, inputElement, disposables))
                .DisposeWith(disposables); // This outer subscription  needs to be managed

            inputElement.SetValue(ActiveSubscriptionProperty, disposables); // Store the main disposable
        }
    }

    private static void HandleReactiveCommandChanged(IReactiveCommand? reactiveCommand, InputElement inputElement, CompositeDisposable disposables)
    {
        // Dispose previous command-specific subscriptions
        disposables.Clear(); // Clears and disposes previous subscriptions in the composite

        if (reactiveCommand == null)
            return;

        InputElement? focusedElementBeforeExecution = null;

        reactiveCommand.IsExecuting
            .ObserveOn(AvaloniaScheduler.Instance) // Ensure UI thread for focus checks
            .Subscribe(isExecuting =>
            {
                if (isExecuting)
                {
                    focusedElementBeforeExecution = inputElement;
                }
                else // Command has finished executing
                {
                    var focusManager = TopLevel.GetTopLevel(inputElement)?.FocusManager;
                    if (focusManager != null &&
                        focusManager.GetFocusedElement() == null &&
                        focusedElementBeforeExecution != null &&
                        inputElement.IsEffectivelyEnabled &&
                        inputElement.IsEffectivelyVisible)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            // Re-fetch focusManager in case the element was detached and reattached.
                            var currentFocusManager = TopLevel.GetTopLevel(inputElement)?.FocusManager;
                            if (currentFocusManager != null &&
                                currentFocusManager.GetFocusedElement() == null &&
                                inputElement.IsEffectivelyEnabled &&
                                inputElement.IsEffectivelyVisible &&
                                inputElement.GetVisualRoot() != null)
                            {
                                inputElement.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                            }

                            focusedElementBeforeExecution = null;
                        }, DispatcherPriority.Background);
                    }
                    else
                    {
                        focusedElementBeforeExecution = null;
                    }
                }
            })
            .DisposeWith(disposables);
    }

    private static IObservable<ICommand?>? GetCommandObservable(ICommandSource srcOwner, AvaloniaObject hostObject)
    {
        if (srcOwner is Button)
        {
            return hostObject.GetObservable(Button.CommandProperty);
        }
        else if (srcOwner is MenuItem)
        {
            return hostObject.GetObservable(MenuItem.CommandProperty);
        }

        // Fallback for other ICommandSource types:
        // Observe general PropertyChanged and filter for "Command"
        // This requires StartWith to get the initial value.
        // return hostObject.GetPropertyChangedObservable()
        //     .Where(args => args.Property.Name == nameof(ICommandSource.Command) && args.Sender == hostObject)
        //     .Select(_ => srcOwner.Command)
        //     .StartWith(srcOwner.Command);

        return default;
    }
}