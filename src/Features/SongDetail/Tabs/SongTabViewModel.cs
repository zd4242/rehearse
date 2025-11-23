using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs;

public class SongTabViewModel : ReactiveObject
{
    [Reactive] public SongMediaBase? Media { get; set; } 
    [Reactive] public ViewModelBase? ViewModel { get; set; }
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public bool IsSelected { get; set; }

    public ICommand? CloseCommand { get; set; }
    public bool IsClosable => CloseCommand != null;
}