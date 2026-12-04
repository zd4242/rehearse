using System.Reactive;
using System.Reactive.Disposables;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs;

/// <summary>
/// A tab in the song detail page. It owns its content view model, and anything wired to that
/// view model for the tab's lifetime belongs in <see cref="Disposables"/>, so closing the tab
/// releases all of it.
/// </summary>
public class SongTabViewModel : ReactiveObject, IInlineRenamable, IDisposable
{
    [Reactive] public MediaBase? Media { get; set; }
    [Reactive] public ViewModelBase? ViewModel { get; set; }
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public bool IsSelected { get; set; }
    [Reactive] public bool IsActiveVideo { get; set; }
    [Reactive] public bool IsRenaming { get; set; }
    [Reactive] public string? EditingName { get; set; }

    public ICommand? CloseCommand { get; set; }
    public ICommand? CommitRenameCommand { get; set; }
    public ICommand? CancelRenameCommand { get; set; }

    [Reactive] public bool IsDropBefore { get; set; }
    [Reactive] public bool IsDropAfter { get; set; }

    // Set while the tab is shown in the split pane instead of the main content area.
    [Reactive] public bool IsDocked { get; set; }

    // Content for the main content area — null while docked, so only the split pane builds its view.
    [ObservableAsProperty] public ViewModelBase? PrimaryContent { get; }

    public bool IsHome => Media == null;
    public bool IsClosable => CloseCommand != null;
    public bool IsVideo => ViewModel is IVideoPlayerViewModel;
    public bool IsTablature => Media is TablatureMedia;
    public bool IsYouTube => Media is YouTubeVideoMedia;
    public bool IsLocalVideo => Media is LocalVideoMedia;
    public ICommand? DownloadCommand => (ViewModel as YouTubeVideoPlayerViewModel)?.RequestDownloadCommand;
    public MediaControlsViewModel? MediaControls => (ViewModel as IVideoPlayerViewModel)?.MediaControlsViewModel;

    // Only tablature can dock: video players host native HWNDs that must never be re-parented.
    public bool CanDock => ViewModel is TablatureDisplayViewModel;

    public ReactiveCommand<Unit, Unit> BeginRenameCommand { get; }

    public CompositeDisposable Disposables { get; } = [];

    public SongTabViewModel()
    {
        this.WhenAnyValue(x => x.ViewModel, x => x.IsDocked, (viewModel, isDocked) => isDocked ? null : viewModel)
            .ToPropertyEx(this, x => x.PrimaryContent)
            .DisposeWith(Disposables);

        BeginRenameCommand = ReactiveCommand.Create(() =>
        {
            if (Media == null)
                return;
            EditingName = Title;
            IsRenaming = true;
        });
    }

    public void Dispose()
    {
        Disposables.Dispose();
        ViewModel?.Dispose();
    }
}
