using Avalonia.Controls;

namespace Rehearse.Features.Shared.Modals.Base;

public partial class ModalWindow : Window
{
    private bool _isClosingIntentionally;

    public ModalWindow()
    {
        InitializeComponent();

        // Prevent Alt+F4 or other OS-driven closes — always close via ModalService.CloseModal(),
        // except when the owner window or application itself is shutting down.
        Closing += (_, e) =>
        {
            if (!_isClosingIntentionally
                && e.CloseReason is not (WindowCloseReason.OwnerWindowClosing or WindowCloseReason.ApplicationShutdown))
                e.Cancel = true;
        };
    }

    internal void CloseIntentionally()
    {
        _isClosingIntentionally = true;
        Close();
    }
}
