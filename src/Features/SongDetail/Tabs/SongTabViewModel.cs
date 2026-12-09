using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs;

/// <summary>
/// A tab in the song detail page. It owns its content view model, and anything wired to that
/// view model for the tab's lifetime belongs in <see cref="Disposables"/> (or <see cref="PlayerDisposables"/>
/// for subscriptions scoped to the current video player instance).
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

    // Set while the tab is shown in the split pane instead of the main content area.
    [Reactive] public bool IsDocked { get; set; }

    // Content for the main content area — null while docked, so only the split pane builds its view.
    [ObservableAsProperty] public ViewModelBase? PrimaryContent { get; }

    public bool IsHome => Media == null;
    public bool IsTablature => Media is TablatureMedia;

    // Only tablature can dock: video players host native HWNDs that must never be re-parented.
    public bool CanDock => ViewModel is TablatureDisplayViewModel;

    [ObservableAsProperty] public bool IsVideo { get; }
    [ObservableAsProperty] public bool IsYouTube { get; }
    [ObservableAsProperty] public bool IsLocalVideo { get; }
    [ObservableAsProperty] public bool CanDownloadYouTube { get; }
    [ObservableAsProperty] public bool CanSwitchVideoSource { get; }
    [ObservableAsProperty] public string SwitchVideoSourceLabel { get; } = string.Empty;
    [ObservableAsProperty] public string? YouTubeUrl { get; }
    [ObservableAsProperty] public bool HasYouTubeUrl { get; }
    [ObservableAsProperty] public ICommand? DownloadCommand { get; }
    [ObservableAsProperty] public MediaControlsViewModel? MediaControls { get; }

    public ReactiveCommand<Unit, Unit> BeginRenameCommand { get; }

    public CompositeDisposable Disposables { get; } = [];
    public SerialDisposable PlayerDisposables { get; }

    public SongTabViewModel()
    {
        var immediate = ImmediateScheduler.Instance;

        PlayerDisposables = new SerialDisposable().DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel, x => x.IsDocked, (viewModel, isDocked) => isDocked ? null : viewModel)
            .ToPropertyEx(this, x => x.PrimaryContent, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel)
            .Select(vm => vm is IVideoPlayerViewModel)
            .ToPropertyEx(this, x => x.IsVideo, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel)
            .Select(vm => vm is YouTubeVideoPlayerViewModel)
            .ToPropertyEx(this, x => x.IsYouTube, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel)
            .Select(vm => vm is LocalVideoPlayerViewModel)
            .ToPropertyEx(this, x => x.IsLocalVideo, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media)
            .Select(media => media is YouTubeVideoMedia)
            .ToPropertyEx(this, x => x.CanDownloadYouTube, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media)
            .Select(media => media is LocalVideoMedia local
                ? local.WhenAnyValue(m => m.SourceYouTubeUrl).Select(url => !string.IsNullOrWhiteSpace(url))
                : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.CanSwitchVideoSource, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsYouTube)
            .Select(isYouTube => isYouTube ? "Switch to Local Video" : "Switch to YouTube Player")
            .ToPropertyEx(this, x => x.SwitchVideoSourceLabel, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media)
            .Select(media => media switch
            {
                YouTubeVideoMedia yt => yt.WhenAnyValue(m => m.YouTubeUrl),
                LocalVideoMedia local => local.WhenAnyValue(m => m.SourceYouTubeUrl),
                _ => Observable.Return<string?>(null)
            })
            .Switch()
            .ToPropertyEx(this, x => x.YouTubeUrl, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.YouTubeUrl)
            .Select(url => !string.IsNullOrWhiteSpace(url))
            .ToPropertyEx(this, x => x.HasYouTubeUrl, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel)
            .Select(vm => (ICommand?)(vm as YouTubeVideoPlayerViewModel)?.RequestDownloadCommand)
            .ToPropertyEx(this, x => x.DownloadCommand, scheduler: immediate)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ViewModel)
            .Select(vm => (vm as IVideoPlayerViewModel)?.MediaControlsViewModel)
            .ToPropertyEx(this, x => x.MediaControls, scheduler: immediate)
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
