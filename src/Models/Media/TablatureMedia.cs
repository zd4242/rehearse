using System.Collections.ObjectModel;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class TablatureMedia : SongMediaBase
{
    [Reactive] public ObservableCollection<Guid> ImageIds { get; set; } = [];

    public TablatureMedia()
    {
        Title = "Tablature";
    }
}