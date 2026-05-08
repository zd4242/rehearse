using System.Reactive;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs;

public class SongTabViewModel : ReactiveObject, IInlineRenamable
{
    [Reactive] public MediaBase? Media { get; set; }
    [Reactive] public ViewModelBase? ViewModel { get; set; }
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public bool IsSelected { get; set; }
    [Reactive] public bool IsRenaming { get; set; }
    [Reactive] public string? EditingName { get; set; }

    public ICommand? CloseCommand { get; set; }
    public ICommand? CommitRenameCommand { get; set; }
    public ICommand? CancelRenameCommand { get; set; }

    [Reactive] public bool IsDropBefore { get; set; }
    [Reactive] public bool IsDropAfter { get; set; }

    public bool IsClosable => CloseCommand != null;

    public ReactiveCommand<Unit, Unit> BeginRenameCommand { get; }

    public SongTabViewModel()
    {
        BeginRenameCommand = ReactiveCommand.Create(() =>
        {
            if (Media == null)
                return;
            EditingName = Title;
            IsRenaming = true;
        });
    }
}
