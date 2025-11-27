using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models;

namespace Rehearse.Features.SongSelect.Components.BulkTagEditModal;

public class SongCheckBoxItemViewModel : ViewModelBase
{
    [Reactive] public Guid SongId { get; set; }
    [Reactive] public string Title { get; set; }
    [Reactive] public string Artist { get; set; }
    [Reactive] public bool IsChecked { get; set; }

    public SongCheckBoxItemViewModel(Song song)
    {
        SongId = song.Id;
        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
    }

    public void SetIsChecked(bool value)
    {
        IsChecked = value;
    }
}