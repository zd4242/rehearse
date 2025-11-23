using ReactiveUI;
using Rehearse.Core;
using Rehearse.Models;

namespace Rehearse.Features.SongSelect.Components.BulkTagEditModal;

public class SongCheckItemViewModel : ViewModelBase
{
    private bool _isUpdatingFromVm;

    public Guid SongId { get; }
    public string Title { get; }
    public string Artist { get; }

    private bool _isChecked;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isUpdatingFromVm)
                return;
                
            this.RaiseAndSetIfChanged(ref _isChecked, value);
        }
    }

    public SongCheckItemViewModel(Song song)
    {
        SongId = song.Id;
        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
    }

    public void SetIsChecked(bool value)
    {
        _isUpdatingFromVm = true;
        IsChecked = value;
        _isUpdatingFromVm = false;
    }
}