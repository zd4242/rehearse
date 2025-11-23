using System.Windows.Input;
using ReactiveUI;
using Rehearse.Core;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs.HomeTab;

public class HomeTabViewModel : ViewModelBase
{
    public ICommand AddTablatureCommand { get; }
    public ICommand AddYouTubeVideoCommand { get; }
    
    private readonly IObserver<SongMediaBase> _addNewTabObserver;

    public HomeTabViewModel(IObserver<SongMediaBase> addNewTabObserver)
    {
        _addNewTabObserver = addNewTabObserver;
        
        AddTablatureCommand = ReactiveCommand.Create(AddTablature);
        AddYouTubeVideoCommand = ReactiveCommand.Create(AddYouTubeVideo);
    }

    private void AddTablature()
    {
        var newMedia = new TablatureMedia { Title = "New Tablature", ImageIds = [] };
        _addNewTabObserver.OnNext(newMedia);
    }

    private void AddYouTubeVideo()
    {
        var newMedia = new YouTubeVideoMedia() { Title = "New YouTube Video" };
        _addNewTabObserver.OnNext(newMedia);
    }
}