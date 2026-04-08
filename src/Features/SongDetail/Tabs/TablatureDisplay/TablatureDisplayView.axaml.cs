using Avalonia.Input;
using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public partial class TablatureDisplayView : ReactiveUserControl<TablatureDisplayViewModel>
{
    private void OnImageDisplayWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not TablatureDisplayViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                viewModel?.ChangeImage(1);
                break;

            case < 0:
                viewModel.ChangeImage(-1);
                break;
        }
    }

    public TablatureDisplayView()
    {
        InitializeComponent();
    }
}