using System.Reactive;
using System.Windows.Input;
using ReactiveUI;
using Rehearse.Core;
using Rehearse.Models.Media;

namespace Rehearse.Features.Tabs.Home;

public class HomeTabViewModel : ViewModelBase
{
    public ICommand AddNewTabCommand { get; }
    
    private readonly IObserver<SongMedia> _addNewTabObserver;

    public HomeTabViewModel(IObserver<SongMedia> addNewTabObserver)
    {
        _addNewTabObserver = addNewTabObserver;
        
        AddNewTabCommand = ReactiveCommand.Create<SongMedia>(media =>
        {
            _addNewTabObserver.OnNext(media);
        });
    }

    public void AddTablature()
    {
        var newMedia = new TablatureMedia { Title = "New Tablature", ImageIds = [] };
        _addNewTabObserver.OnNext(newMedia);
    }

    public void AddYouTubeVideo()
    {
        var newMedia = new YouTubeVideoMedia() { Title = "New YouTube Video" };
        _addNewTabObserver.OnNext(newMedia);
    }
}