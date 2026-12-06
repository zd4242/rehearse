using Avalonia.Input;

namespace Rehearse.Features.Shared.Controls;

public partial class ResizeGrip : UserControl
{
    public ResizeGrip()
    {
        InitializeComponent();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var window = TopLevel.GetTopLevel(this) as Window;
        var target = window?.Owner as Window ?? window;
        target?.BeginResizeDrag(WindowEdge.SouthEast, e);
        e.Handled = true;
    }
}
