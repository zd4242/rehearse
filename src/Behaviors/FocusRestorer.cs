using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;

namespace SongLibrary.Behaviors;

public class FocusRestorer
{
    static FocusRestorer() // Todo: Inject logger??
    {
        RestoreFocusAfterCommandProperty.Changed.AddClassHandler<Interactive>(OnRestoreFocusAfterCommandChanged);
    }

    // Stores the main subscription for observing command changes and IsExecuting
    private static readonly AttachedProperty<IDisposable?> _activeSubscriptionProperty =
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

    public static void OnRestoreFocusAfterCommandChanged(AvaloniaObject obj, AvaloniaPropertyChangedEventArgs e)
    {
        if (obj is not ICommandSource commandSource || obj is not InputElement inputElement)
        {
            return;
        }

        // Clear previous subscription if any
        var oldSubscription = inputElement.GetValue(_activeSubscriptionProperty);
        oldSubscription?.Dispose();
        inputElement.SetValue(_activeSubscriptionProperty, null);

        if ((bool?)e.NewValue == true)
        {
            var compositeDisposable = new CompositeDisposable();
            var innerSerialDisposable = new SerialDisposable().DisposeWith(compositeDisposable);

            GetCommandObservable(commandSource, obj)
                ?.Select(cmd => cmd as IReactiveCommand) // We only care about IReactiveCommand
                .Subscribe(reactiveCommand => HandleReactiveCommandChanged(reactiveCommand, inputElement, innerSerialDisposable))
                .DisposeWith(compositeDisposable);

            inputElement.SetValue(_activeSubscriptionProperty, compositeDisposable); // Store the main disposable
        }
    }

    private static void HandleReactiveCommandChanged(IReactiveCommand? reactiveCommand,
        InputElement inputElement, SerialDisposable serialDisposable)
    {
        if (reactiveCommand == null)
        {
            serialDisposable.Disposable = null;
            return;
        }

        InputElement? focusedElementBeforeExecution = null;

        // Assign new subscription (disposes of any previous one)
        serialDisposable.Disposable = reactiveCommand.IsExecuting
            .ObserveOn(RxApp.MainThreadScheduler) // Ensure UI thread for focus checks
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
            });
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