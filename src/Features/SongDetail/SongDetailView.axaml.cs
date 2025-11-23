using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongDetail;

public partial class SongDetailView : ReactiveUserControl<SongDetailViewModel>
{
    public SongDetailView()
    {
        InitializeComponent();
    }
}