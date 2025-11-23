using Avalonia.ReactiveUI;

namespace Rehearse.Features.Shared.Modals.Base;

public partial class Modal : ReactiveUserControl<ModalViewModel>
{
    public Modal()
    {
        InitializeComponent();
    }
}