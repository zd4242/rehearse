using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Windows.Input;
using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Core.Input;
using Rehearse.Enums;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Features.Shared.Modals.EditSong;
using Rehearse.Features.Shared.Modals.TablatureExtraction;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using Rehearse.Features.SongDetail.Tabs;
using Rehearse.Features.SongDetail.Tabs.HomeTab;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail;

public class SongDetailViewModel : ViewModelBase
{
    private static readonly int _lastPracticedUpdateDelaySeconds = 5;
    private static readonly double _minSidebarWidth = 260;
    private static readonly double _maxSidebarWidth = 600;
    private static readonly double _sidebarCollapseWidth = 140;
    private static readonly double _sidebarReopenWidth = 165;
    private static readonly double _transportBarCollapseRatio = 0.5;
    private static readonly double _transportBarReopenRatio = 0.65;
    private static readonly double _minSplitPaneWidth = 280;
    private static readonly double _maxSplitPaneWidth = 1200;

    [Reactive] public string? Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string? LastPracticedText { get; set; }
    [Reactive] public string? Notes { get; set; }

    [Reactive] public ObservableCollection<SongTabViewModel> SongTabViewModels { get; set; } = [];
    [Reactive] public SongTabViewModel? HomeTab { get; private set; }
    [Reactive] public SongTabViewModel? SelectedTab { get; set; }
    [Reactive] public SongTabViewModel? SelectedMediaTab { get; set; }

    // Scrollable media tabs shown in the header TabStrip (excludes the pinned Home tab).
    public ObservableCollection<SongTabViewModel> MediaTabViewModels { get; } = [];

    // The video whose loop sections and transport controls are shown. Stays set while a
    // non-video tab is selected, since a hidden video keeps playing and remains controllable.
    [Reactive] public SongTabViewModel? ActiveVideoTab { get; set; }

    // Mirrors of SongTabViewModels that receive Add/Remove/Clear but NEVER Move events. The
    // content-area ItemsControl hosts the video players' native HWNDs (CEF and VLC), which stop
    // rendering correctly if a tab reorder detaches and re-attaches their containers.
    // VideoTabViewModels is the video-only subset that backs the per-video sidebar panels.
    public ObservableCollection<SongTabViewModel> SongTabViewModelsForContent { get; } = [];
    public ObservableCollection<SongTabViewModel> VideoTabViewModels { get; } = [];

    [Reactive] public bool IsSidebarOpen { get; set; }
    [Reactive] public bool IsDraggingSidebar { get; private set; }
    [Reactive] public SidebarPanel ActiveSidebarPanel { get; set; }
    [Reactive] public double SidebarWidth { get; set; }
    [Reactive] public bool IsTransportBarOpen { get; set; }
    [Reactive] public bool IsDraggingTransportBar { get; private set; }
    [ObservableAsProperty] public bool IsSidebarResizerVisible { get; }
    [ObservableAsProperty] public bool IsTransportResizerVisible { get; }
    [ObservableAsProperty] public bool IsLoopsPanelVisible { get; }
    [ObservableAsProperty] public bool IsNotesPanelVisible { get; }
    [ObservableAsProperty] public bool CanToggleLoopsPanel { get; }
    [ObservableAsProperty] public bool CanToggleTransportBar { get; }
    [ObservableAsProperty] public bool IsTransportBarVisible { get; }
    [ObservableAsProperty] public bool IsTransportBarCollapsedHandleVisible { get; }
    [ObservableAsProperty] public bool IsActiveVideoPlaying { get; }
    [ObservableAsProperty] public bool IsTransportBarPlayingIndicatorVisible { get; }
    [ObservableAsProperty] public bool CanDownloadSelectedYouTube { get; }
    [ObservableAsProperty] public bool CanSwitchSelectedVideoSource { get; }
    [ObservableAsProperty] public string SelectedSwitchVideoSourceLabel { get; } = string.Empty;
    [ObservableAsProperty] public bool SelectedTabHasYouTubeUrl { get; }
    [ObservableAsProperty] public bool IsSelectedTabVideo { get; }

    // Tablature tab shown in the split pane beside the selected tab.
    [Reactive] public SongTabViewModel? SecondaryTab { get; set; }
    [Reactive] public SplitPane ActivePane { get; set; }
    [Reactive] public double SplitPaneWidth { get; set; }
    [Reactive] public bool HasDockableTabs { get; set; }
    [ObservableAsProperty] public bool IsSplitActive { get; }
    [ObservableAsProperty] public bool IsSecondaryPaneActive { get; }

    public ICommand NavigateBackCommand { get; }
    public ICommand SelectHomeTabCommand { get; }
    public ICommand SelectSidebarPanelCommand { get; }
    public ICommand CloseSidebarCommand { get; }
    public ICommand ToggleTransportBarCommand { get; }
    public ICommand DockTabCommand { get; }
    public ICommand CloseSplitCommand { get; }
    public ICommand ToggleSplitCommand { get; }
    public ICommand EditSongCommand { get; }
    public ICommand DownloadSelectedYouTubeCommand { get; }
    public ICommand ToggleVideoSourceCommand { get; }
    public ICommand ToggleSelectedVideoSourceCommand { get; }
    public ICommand OpenYouTubeUrlCommand { get; }
    public ICommand OpenSelectedYouTubeUrlCommand { get; }
    public ICommand ExtractTablatureFromTabCommand { get; }
    public ICommand ExtractTablatureFromSelectedVideoCommand { get; }

    private readonly Subject<Unit> _navigateBackSubject;
    public IObservable<Unit> NavigateBack => _navigateBackSubject;

    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly IModalService _modalService;
    private readonly ITagManagementService _tagManagementService;
    private readonly IYouTubeVideoDownloaderService _youTubeVideoDownloaderService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly IImageStorageService _imageStorageService;
    private readonly IMediaLinkService _mediaLinkService;
    private readonly ISettingsService _settingsService;
    private readonly ISongStateService _songStateService;
    private readonly Func<TablatureDisplayViewModel> _tablatureDisplayVmFactory;
    private readonly Func<YouTubeVideoPlayerViewModel> _youTubeVideoPlayerVmFactory;
    private readonly Func<LocalVideoPlayerViewModel> _localVideoPlayerVmFactory;

    private readonly Func<IObserver<MediaBase>, HomeTabViewModel> _homeTabVmFactory;
    private readonly TablatureExtractionModalFactory? _tablatureExtractionModalFactory;
    private Song? _currentSong;
    private SongTabViewModel? _lastDockedTab;
    private double _sidebarWidthBeforeDrag;
    private double _transportBarHeightBeforeDrag;
    private bool _transportBarOpenBeforeDrag;
    private bool _isReorderingTabs;
    private bool _isLoadingSong;

    private static readonly TimeSpan NotesAutoSaveDelay = TimeSpan.FromMilliseconds(750);

    private bool ShouldPersistLayoutState =>
        _settingsService.Current is { RememberSongState: true, RememberLayoutState: true };

    public Guid? CurrentSongId => _currentSong?.Id;

    public SongDetailViewModel(
        ISongDataService songDataService,
        INotificationService notificationService,
        IModalService modalService,
        ITagManagementService tagManagementService,
        IYouTubeVideoDownloaderService youTubeVideoDownloaderService,
        IHotkeyService hotkeyService,
        IVideoStorageService videoStorageService,
        IImageStorageService imageStorageService,
        IMediaLinkService mediaLinkService,
        ISettingsService settingsService,
        ISongStateService songStateService,
        Func<TablatureDisplayViewModel> tablatureDisplayVmFactory,
        Func<YouTubeVideoPlayerViewModel> youTubeVideoPlayerVmFactory,
        Func<LocalVideoPlayerViewModel> localVideoPlayerVmFactory,
        Func<IObserver<MediaBase>, HomeTabViewModel> homeTabVmFactory,
        TablatureExtractionModalFactory? tablatureExtractionModalFactory = null)
    {
        _songDataService = songDataService;
        _notificationService = notificationService;
        _modalService = modalService;
        _tagManagementService = tagManagementService;
        _youTubeVideoDownloaderService = youTubeVideoDownloaderService;
        _videoStorageService = videoStorageService;
        _imageStorageService = imageStorageService;
        _mediaLinkService = mediaLinkService;
        _settingsService = settingsService;
        _songStateService = songStateService;
        _tablatureDisplayVmFactory = tablatureDisplayVmFactory;
        _youTubeVideoPlayerVmFactory = youTubeVideoPlayerVmFactory;
        _localVideoPlayerVmFactory = localVideoPlayerVmFactory;
        _homeTabVmFactory = homeTabVmFactory;
        _tablatureExtractionModalFactory = tablatureExtractionModalFactory;

        _navigateBackSubject = new Subject<Unit>();
        _navigateBackSubject.DisposeWith(Disposables);
        NavigateBackCommand = ReactiveCommand.Create(() =>
        {
            CaptureCurrentState();
            _ = _songStateService.FlushAsync();
            _navigateBackSubject.OnNext(Unit.Default);
        });

        var layout = settingsService.Current;
        IsSidebarOpen = layout.IsSidebarOpen;
        ActiveSidebarPanel = layout.SidebarPanel;
        SidebarWidth = Math.Clamp(layout.SidebarWidth, _minSidebarWidth, _maxSidebarWidth);
        IsTransportBarOpen = layout.IsTransportBarOpen;

        // Clicking the open panel's rail button collapses the sidebar; any other button opens it.
        SelectSidebarPanelCommand = ReactiveCommand.Create<SidebarPanel>(panel =>
        {
            IsSidebarOpen = !(IsSidebarOpen && ActiveSidebarPanel == panel);
            ActiveSidebarPanel = panel;
            _settingsService.Update(s =>
            {
                s.IsSidebarOpen = IsSidebarOpen;
                s.SidebarPanel = panel;
            });
            PersistSidebarState();
        });

        this.WhenAnyValue(x => x.IsSidebarOpen, x => x.IsDraggingSidebar,
                (open, dragging) => open || dragging)
            .ToPropertyEx(this, x => x.IsSidebarResizerVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsSidebarOpen, x => x.ActiveSidebarPanel,
                (open, panel) => open && panel == SidebarPanel.Loops)
            .ToPropertyEx(this, x => x.IsLoopsPanelVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab, x => x.IsLoopsPanelVisible,
                (videoTab, isVisible) => videoTab != null || isVisible)
            .ToPropertyEx(this, x => x.CanToggleLoopsPanel)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsSidebarOpen, x => x.ActiveSidebarPanel,
                (open, panel) => open && panel == SidebarPanel.Notes)
            .ToPropertyEx(this, x => x.IsNotesPanelVisible)
            .DisposeWith(Disposables);

        CloseSidebarCommand = ReactiveCommand.Create(CloseSidebar);

        var canToggleTransportBar = this.WhenAnyValue(x => x.ActiveVideoTab)
            .Select(videoTab => videoTab != null);

        canToggleTransportBar
            .ToPropertyEx(this, x => x.CanToggleTransportBar)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab, x => x.IsTransportBarOpen,
                (videoTab, open) => videoTab != null && open)
            .ToPropertyEx(this, x => x.IsTransportBarVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab, x => x.IsTransportBarOpen, x => x.IsDraggingTransportBar,
                (videoTab, open, dragging) => videoTab != null && (open || dragging))
            .ToPropertyEx(this, x => x.IsTransportResizerVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab, x => x.IsTransportBarOpen, x => x.IsDraggingTransportBar,
                (videoTab, open, dragging) => videoTab != null && !open && !dragging)
            .ToPropertyEx(this, x => x.IsTransportBarCollapsedHandleVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab)
            .Select(tab => tab != null
                ? tab.WhenAnyValue(t => t.MediaControls)
                    .Select(mc => mc != null ? mc.WhenAnyValue(m => m.IsPlaying) : Observable.Return(false))
                    .Switch()
                : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.IsActiveVideoPlaying)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsTransportBarCollapsedHandleVisible, x => x.IsActiveVideoPlaying,
                (collapsed, playing) => collapsed && playing)
            .ToPropertyEx(this, x => x.IsTransportBarPlayingIndicatorVisible)
            .DisposeWith(Disposables);

        ToggleTransportBarCommand = ReactiveCommand.Create(() =>
        {
            IsTransportBarOpen = !IsTransportBarOpen;
            _settingsService.Update(s => s.IsTransportBarOpen = IsTransportBarOpen);
            PersistTransportBarState();
        }, canToggleTransportBar);

        this.WhenAnyValue(x => x.SelectedTab)
            .Select(tab => tab != null ? tab.WhenAnyValue(t => t.CanDownloadYouTube) : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.CanDownloadSelectedYouTube)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedTab)
            .Select(tab => tab != null ? tab.WhenAnyValue(t => t.CanSwitchVideoSource) : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.CanSwitchSelectedVideoSource)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedTab)
            .Select(tab => tab != null ? tab.WhenAnyValue(t => t.SwitchVideoSourceLabel) : Observable.Return(string.Empty))
            .Switch()
            .ToPropertyEx(this, x => x.SelectedSwitchVideoSourceLabel)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedTab)
            .Select(tab => tab != null ? tab.WhenAnyValue(t => t.HasYouTubeUrl) : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.SelectedTabHasYouTubeUrl)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedTab)
            .Select(tab => tab != null ? tab.WhenAnyValue(t => t.IsVideo) : Observable.Return(false))
            .Switch()
            .ToPropertyEx(this, x => x.IsSelectedTabVideo)
            .DisposeWith(Disposables);

        DownloadSelectedYouTubeCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedTab?.DownloadCommand is { } command && command.CanExecute(null))
                command.Execute(null);
        });

        ToggleVideoSourceCommand = ReactiveCommand.CreateFromTask<SongTabViewModel>(ToggleVideoSourceAsync);

        ToggleSelectedVideoSourceCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (SelectedTab != null)
                await ToggleVideoSourceAsync(SelectedTab);
        });

        OpenYouTubeUrlCommand = ReactiveCommand.Create<SongTabViewModel>(OpenYouTubeUrl);

        OpenSelectedYouTubeUrlCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedTab != null)
                OpenYouTubeUrl(SelectedTab);
        });

        ExtractTablatureFromTabCommand = ReactiveCommand.Create<SongTabViewModel>(ShowTablatureExtractionModalForTab);

        ExtractTablatureFromSelectedVideoCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedTab != null)
                ShowTablatureExtractionModalForTab(SelectedTab);
        });

        SplitPaneWidth = Math.Clamp(layout.SplitPaneWidth, _minSplitPaneWidth, _maxSplitPaneWidth);

        DockTabCommand = ReactiveCommand.Create<SongTabViewModel>(DockTab);

        CloseSplitCommand = ReactiveCommand.Create(() =>
        {
            SetSecondaryTab(null);
            PersistDockedTab();
        });

        ToggleSplitCommand = ReactiveCommand.Create(() =>
        {
            if (SecondaryTab != null)
            {
                SetSecondaryTab(null);
                PersistDockedTab();
                return;
            }

            var tab = _lastDockedTab != null && SongTabViewModels.Contains(_lastDockedTab)
                ? _lastDockedTab
                : SongTabViewModels.FirstOrDefault(t => t.CanDock);
            if (tab != null)
                DockTab(tab);
        });

        this.WhenAnyValue(x => x.SecondaryTab)
            .Select(tab => tab != null)
            .ToPropertyEx(this, x => x.IsSplitActive)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SecondaryTab, x => x.ActivePane,
                (tab, pane) => tab != null && pane == SplitPane.Secondary)
            .ToPropertyEx(this, x => x.IsSecondaryPaneActive)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Notes)
            .Throttle(NotesAutoSaveDelay, RxApp.MainThreadScheduler)
            .Where(notes => _currentSong != null && notes != null && notes != _currentSong.Notes)
            .SelectMany(async notes =>
            {
                _currentSong!.Notes = notes!;
                return await SaveCurrentSongAsync();
            })
            .Subscribe()
            .DisposeWith(Disposables);

        EditSongCommand = ReactiveCommand.Create(() =>
        {
            if (_currentSong != null)
                _modalService.ShowModal(CreateEditSongViewModel(_currentSong));
        });

        SelectHomeTabCommand = ReactiveCommand.Create(() =>
        {
            if (HomeTab != null)
                SelectedTab = HomeTab;
        });

        // Manage the IsSelected state of tabs
        this.WhenAnyValue(x => x.SelectedTab)
            .Subscribe(selected =>
            {
                if (SongTabViewModels == null)
                    return;

                foreach (var tab in SongTabViewModels)
                {
                    tab.IsSelected = tab == selected;
                }

                // TabStrip briefly changes its selection while a tab is moved; ignore that.
                if (_isReorderingTabs || selected == null)
                    return;

                SelectedMediaTab = selected.IsHome ? null : selected;

                if (selected.IsVideo)
                    ActiveVideoTab = selected;
                else if (selected.IsTablature)
                    AutoBindActiveVideoForTablature(selected);

                // A tab can't be shown in both panes, so selecting the docked tab brings it back.
                if (selected == SecondaryTab)
                {
                    SetSecondaryTab(null);
                    PersistDockedTab();
                }

                ActivePane = SplitPane.Primary;
                PersistSelectedTabState();
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedMediaTab)
            .Subscribe(mediaTab =>
            {
                if (_isReorderingTabs || mediaTab == null || SelectedTab == mediaTab)
                    return;

                SelectedTab = mediaTab;
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ActiveVideoTab)
            .Subscribe(active =>
            {
                foreach (var tab in VideoTabViewModels)
                    tab.IsActiveVideo = tab == active;

                SyncAllTablatureVideoBindings();
                PersistSelectedTabState();
            })
            .DisposeWith(Disposables);

        // Keep the mirror collections in sync with the tab collection, but intentionally skip
        // Move events so their ItemsControl visual trees never rearrange.
        SongTabViewModels.CollectionChanged += (_, args) =>
        {
            switch (args.Action)
            {
                case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
                    if (args.NewItems != null)
                        foreach (SongTabViewModel item in args.NewItems)
                            AddToMirrors(item);
                    break;
                case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
                    if (args.OldItems != null)
                        foreach (SongTabViewModel item in args.OldItems)
                            RemoveFromMirrors(item);
                    break;
                case System.Collections.Specialized.NotifyCollectionChangedAction.Reset:
                    HomeTab = null;
                    MediaTabViewModels.Clear();
                    SelectedMediaTab = null;
                    SongTabViewModelsForContent.Clear();
                    VideoTabViewModels.Clear();
                    ActiveVideoTab = null;
                    SetSecondaryTab(null);
                    _lastDockedTab = null;
                    break;
                // Move: intentionally not mirrored — keeps video-player containers stable.
            }

            HasDockableTabs = SongTabViewModels.Any(t => t.CanDock);
        };

        SetUpHotkeys(hotkeyService);
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // Tab containers are only hidden when deselected, so their hotkeys stay registered.
            // Publishing the pane the user last interacted with lets the service pick the
            // registration they expect (e.g. arrows turn tablature pages vs. seek the video).
            this.WhenAnyValue(x => x.SelectedTab, x => x.SecondaryTab, x => x.IsSecondaryPaneActive,
                    (selected, secondary, secondaryActive) => secondaryActive ? secondary : selected)
                .Select(tab => tab != null ? tab.WhenAnyValue(t => t.ViewModel) : Observable.Return<ViewModelBase?>(null))
                .Switch()
                .Subscribe(scope => hotkeyService.ActiveScope = scope)
                .DisposeWith(d);

            Disposable.Create(() => hotkeyService.ActiveScope = null).DisposeWith(d);

            // MB4 -> navigate back
            hotkeyService.RegisterMouse(
                new MouseGesture(MouseButton.XButton1),
                NavigateBackCommand
            ).DisposeWith(d);

            // ctrl + tab -> select the next tab
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Tab, KeyModifiers.Control),
                ReactiveCommand.Create(() => CycleSelectedTab(1))
            ).DisposeWith(d);

            // ctrl + shift + tab -> select the previous tab
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift),
                ReactiveCommand.Create(() => CycleSelectedTab(-1))
            ).DisposeWith(d);

            // ctrl + \ -> toggle the tablature split pane
            hotkeyService.RegisterKey(
                new KeyGesture(Key.OemPipe, KeyModifiers.Control),
                ToggleSplitCommand
            ).DisposeWith(d);

            // ctrl + b -> toggle the bottom media controls bar
            hotkeyService.RegisterKey(
                new KeyGesture(Key.B, KeyModifiers.Control),
                ToggleTransportBarCommand
            ).DisposeWith(d);
        });
    }

    private void AddToMirrors(SongTabViewModel tab)
    {
        if (tab.IsHome)
            HomeTab = tab;
        else
            MediaTabViewModels.Add(tab);

        SongTabViewModelsForContent.Add(tab);
        if (tab.IsVideo)
        {
            VideoTabViewModels.Add(tab);
            SyncTablatureSourceVideoAvailability();
            SyncAllTablatureVideoBindings();

            tab.WhenAnyValue(t => t.ViewModel)
                .Skip(1)
                .Subscribe(_ => SyncAllTablatureVideoBindings())
                .DisposeWith(tab.Disposables);
        }
        else if (tab.IsTablature)
        {
            SyncTablatureVideoBinding(tab);
        }
    }

    private void RemoveFromMirrors(SongTabViewModel tab)
    {
        if (HomeTab == tab)
            HomeTab = null;

        MediaTabViewModels.Remove(tab);
        SongTabViewModelsForContent.Remove(tab);
        if (VideoTabViewModels.Remove(tab))
        {
            SyncTablatureSourceVideoAvailability();
            SyncAllTablatureVideoBindings();
        }
        if (ActiveVideoTab == tab)
            ActiveVideoTab = null;
        if (_lastDockedTab == tab)
            _lastDockedTab = null;
        if (SecondaryTab == tab)
        {
            SetSecondaryTab(null);
            PersistDockedTab();
        }
    }

    private void DockTab(SongTabViewModel tab)
    {
        if (!tab.CanDock || tab == SecondaryTab)
            return;

        if (SelectedTab == tab)
            SelectedTab = ActiveVideoTab ?? SongTabViewModels.FirstOrDefault(t => t != tab && !t.IsDocked);

        SetSecondaryTab(tab);
        PersistDockedTab();
        ActivePane = SplitPane.Secondary;
    }

    private void SetSecondaryTab(SongTabViewModel? tab)
    {
        if (SecondaryTab != null)
        {
            SecondaryTab.IsDocked = false;
            if (SecondaryTab.ViewModel is TablatureDisplayViewModel prevTabVm)
                prevTabVm.IsDockedInSplit = false;
        }

        SecondaryTab = tab;

        if (tab == null)
        {
            ActivePane = SplitPane.Primary;
            return;
        }

        tab.IsDocked = true;
        if (tab.ViewModel is TablatureDisplayViewModel dockedTabVm)
            dockedTabVm.IsDockedInSplit = true;
        _lastDockedTab = tab;
    }

    private void PersistDockedTab()
    {
        if (_currentSong == null || _isLoadingSong || !ShouldPersistLayoutState)
            return;

        var songId = _currentSong.Id;
        var mediaId = SecondaryTab?.Media?.Id;
        _songStateService.UpdateSongState(songId, state =>
        {
            state.HasExplicitDockedState = true;
            state.DockedTablatureMediaId = mediaId;
        });
    }

    private void PersistSidebarState()
    {
        if (_currentSong == null || _isLoadingSong || !ShouldPersistLayoutState)
            return;

        var songId = _currentSong.Id;
        var isOpen = IsSidebarOpen;
        var panel = ActiveSidebarPanel;
        _songStateService.UpdateSongState(songId, state =>
        {
            state.IsSidebarOpen = isOpen;
            state.SidebarPanel = panel;
        });
    }

    private void PersistTransportBarState()
    {
        if (_currentSong == null || _isLoadingSong || !ShouldPersistLayoutState)
            return;

        var songId = _currentSong.Id;
        var isOpen = IsTransportBarOpen;
        _songStateService.UpdateSongState(songId, state => state.IsTransportBarOpen = isOpen);
    }

    private void PersistSelectedTabState()
    {
        if (_currentSong == null || _isLoadingSong || _isReorderingTabs || !ShouldPersistLayoutState)
            return;

        var songId = _currentSong.Id;
        var selected = SelectedTab;
        var activeVideoId = ActiveVideoTab?.Media?.Id;

        _songStateService.UpdateSongState(songId, state =>
        {
            if (selected != null)
            {
                state.IsHomeTabSelected = selected.IsHome;
                state.SelectedTabMediaId = selected.Media?.Id;
            }

            state.ActiveVideoMediaId = activeVideoId;
        });
    }

    public void CaptureCurrentState()
    {
        if (_currentSong == null)
            return;

        var settings = _settingsService.Current;
        if (!settings.RememberSongState)
            return;

        var songId = _currentSong.Id;
        _songStateService.UpdateSongState(songId, state =>
        {
            if (settings.RememberLayoutState)
            {
                if (SelectedTab != null)
                {
                    state.IsHomeTabSelected = SelectedTab.IsHome;
                    state.SelectedTabMediaId = SelectedTab.Media?.Id;
                }

                state.ActiveVideoMediaId = ActiveVideoTab?.Media?.Id;
                state.HasExplicitDockedState = true;
                state.DockedTablatureMediaId = SecondaryTab?.Media?.Id;
                state.IsSidebarOpen = IsSidebarOpen;
                state.SidebarPanel = ActiveSidebarPanel;
                state.IsTransportBarOpen = IsTransportBarOpen;
            }

            if (settings.RememberVideoPlaybackState)
            {
                foreach (var tab in SongTabViewModels)
                {
                    if (tab.Media != null && tab.ViewModel is IVideoPlayerViewModel videoVm)
                        videoVm.CaptureState(state.GetOrCreateVideoState(tab.Media.Id));
                }
            }

            if (settings.RememberTablatureState)
            {
                foreach (var tab in SongTabViewModels)
                {
                    if (tab.Media != null && tab.ViewModel is TablatureDisplayViewModel tabVm)
                        tabVm.CaptureState(state.GetOrCreateTablatureState(tab.Media.Id));
                }
            }
        });
    }

    public void ResizeSplitPane(double delta)
    {
        SplitPaneWidth = Math.Clamp(SplitPaneWidth + delta, _minSplitPaneWidth, _maxSplitPaneWidth);
    }

    public void CommitSplitPaneWidth()
    {
        _settingsService.Update(s => s.SplitPaneWidth = SplitPaneWidth);
    }

    public void BeginSidebarResize()
    {
        _sidebarWidthBeforeDrag = SidebarWidth;
        IsDraggingSidebar = true;
    }

    public void UpdateSidebarDragWidth(double desiredWidth)
    {
        if (!IsDraggingSidebar)
            return;

        if (IsSidebarOpen)
        {
            if (desiredWidth <= _sidebarCollapseWidth)
            {
                IsSidebarOpen = false;
                return;
            }

            SidebarWidth = Math.Clamp(desiredWidth, _minSidebarWidth, _maxSidebarWidth);
        }
        else if (desiredWidth >= _sidebarReopenWidth)
        {
            SidebarWidth = Math.Clamp(desiredWidth, _minSidebarWidth, _maxSidebarWidth);
            IsSidebarOpen = true;
        }
    }

    // Persisted only once a resize finishes, since every settings update writes to disk.
    public void EndSidebarResize()
    {
        if (!IsDraggingSidebar)
            return;

        IsDraggingSidebar = false;

        if (IsSidebarOpen)
        {
            _settingsService.Update(s => s.SidebarWidth = SidebarWidth);
            return;
        }

        SidebarWidth = Math.Clamp(_sidebarWidthBeforeDrag, _minSidebarWidth, _maxSidebarWidth);
        _settingsService.Update(s => s.IsSidebarOpen = false);
        PersistSidebarState();
    }

    private void CloseSidebar()
    {
        if (!IsSidebarOpen)
            return;

        IsSidebarOpen = false;
        _settingsService.Update(s => s.IsSidebarOpen = false);
        PersistSidebarState();
    }

    public void BeginTransportBarDrag(double currentHeight)
    {
        if (ActiveVideoTab == null)
            return;

        _transportBarHeightBeforeDrag = Math.Max(currentHeight, 60);
        _transportBarOpenBeforeDrag = IsTransportBarOpen;
        IsDraggingTransportBar = true;
    }

    public void UpdateTransportBarDragHeight(double desiredHeight)
    {
        if (!IsDraggingTransportBar)
            return;

        if (IsTransportBarOpen)
        {
            if (desiredHeight <= _transportBarHeightBeforeDrag * _transportBarCollapseRatio)
                IsTransportBarOpen = false;
        }
        else if (desiredHeight >= _transportBarHeightBeforeDrag * _transportBarReopenRatio)
        {
            IsTransportBarOpen = true;
        }
    }

    public void EndTransportBarDrag()
    {
        if (!IsDraggingTransportBar)
            return;

        IsDraggingTransportBar = false;

        if (IsTransportBarOpen == _transportBarOpenBeforeDrag)
            return;

        _settingsService.Update(s => s.IsTransportBarOpen = IsTransportBarOpen);
        PersistTransportBarState();
    }

    // Skips the docked tab, since selecting it would pull it out of the split pane.
    private void CycleSelectedTab(int offset)
    {
        var cyclableTabs = SongTabViewModels.Where(t => !t.IsDocked).ToList();
        var tabCount = cyclableTabs.Count;
        if (tabCount < 2 || SelectedTab == null)
            return;

        var currentIndex = cyclableTabs.IndexOf(SelectedTab);
        if (currentIndex < 0)
            return;

        SelectedTab = cyclableTabs[((currentIndex + offset) % tabCount + tabCount) % tabCount];
    }

    public void LoadSong(Song song)
    {
        _isLoadingSong = true;
        try
        {
            _currentSong = song;
            Title = song.Title;
            Artist = song.Artist ?? string.Empty;
            LastPracticedText = $"Last practiced: {song.LastPracticed:MMMM d, yyyy}";
            Notes = song.Notes;

            var settings = _settingsService.Current;
            var savedState = settings.RememberSongState ? _songStateService.GetSongState(song.Id) : null;
            var rememberLayout = settings.RememberSongState && settings.RememberLayoutState;
            var rememberVideo = settings.RememberSongState && settings.RememberVideoPlaybackState;
            var rememberTablature = settings.RememberSongState && settings.RememberTablatureState;

            IsSidebarOpen = rememberLayout && savedState?.IsSidebarOpen is { } savedOpen
                ? savedOpen
                : settings.IsSidebarOpen;
            ActiveSidebarPanel = rememberLayout && savedState?.SidebarPanel is { } savedPanel
                ? savedPanel
                : settings.SidebarPanel;
            IsTransportBarOpen = rememberLayout && savedState?.IsTransportBarOpen is { } savedTransportOpen
                ? savedTransportOpen
                : settings.IsTransportBarOpen;

            DisposeSongTabViewModels();
            SongTabViewModels.Clear();

            var addNewTabSubject = new Subject<MediaBase>().DisposeWith(Disposables);
            addNewTabSubject
                .Select(media => Observable.FromAsync(() => AddMediaTabAsync(media)))
                .Concat()
                .Subscribe()
                .DisposeWith(Disposables);

            var homeTab = new SongTabViewModel
            {
                Title = "Home",
                Media = null,
                ViewModel = _homeTabVmFactory(addNewTabSubject)
            };
            SongTabViewModels.Add(homeTab);

            foreach (var media in song.Media)
            {
                TablatureMediaState? savedTabState = null;
                if (rememberTablature && savedState?.Tablatures != null)
                    savedState.Tablatures.TryGetValue(media.Id, out savedTabState);

                var tabVm = CreateSongTabViewModelFromMedia(media, savedTabState);
                if (tabVm != null)
                    SongTabViewModels.Add(tabVm);
            }

            if (rememberLayout)
            {
                var dockedMediaId = savedState?.HasExplicitDockedState == true
                    ? savedState.DockedTablatureMediaId
                    : song.DockedTablatureMediaId;

                var dockedTab = SongTabViewModels.FirstOrDefault(t => t.CanDock && t.Media?.Id == dockedMediaId);
                if (dockedTab != null)
                    SetSecondaryTab(dockedTab);
            }

            var initialSelectedTab = ResolveInitialSelectedTab(homeTab, savedState, rememberLayout, settings.DefaultVideoPlayer);

            // Configure video players after deciding the initially selected tab so AutoplayOnSongOpen
            // only starts the tab the user lands on.
            foreach (var tab in SongTabViewModels)
            {
                if (tab.Media != null && tab.ViewModel is IVideoPlayerViewModel videoVm)
                {
                    VideoMediaState? savedVideoState = null;
                    if (rememberVideo && savedState?.Videos != null)
                        savedState.Videos.TryGetValue(tab.Media.Id, out savedVideoState);

                    videoVm.ConfigureInitialState(savedVideoState, isInitiallySelectedTab: tab == initialSelectedTab);
                }
            }

            SelectedTab = initialSelectedTab;

            if (!SelectedTab.IsVideo && rememberLayout && savedState?.ActiveVideoMediaId is { } activeVideoId)
            {
                var restoredActiveVideo = VideoTabViewModels.FirstOrDefault(t => t.Media?.Id == activeVideoId);
                if (restoredActiveVideo != null)
                    ActiveVideoTab = restoredActiveVideo;
            }

            if (SelectedTab.IsTablature)
                AutoBindActiveVideoForTablature(SelectedTab);

            SyncAllTablatureVideoBindings();
        }
        finally
        {
            _isLoadingSong = false;
        }

        // Only counts as practice once the song has been open a few seconds.
        Observable.Timer(TimeSpan.FromSeconds(_lastPracticedUpdateDelaySeconds), RxApp.MainThreadScheduler)
            .SelectMany(_ => Observable.FromAsync(() =>
            {
                song.LastPracticed = DateTime.Now;
                return SaveCurrentSongAsync();
            }))
            .Subscribe()
            .DisposeWith(Disposables);
    }

    private SongTabViewModel ResolveInitialSelectedTab(
        SongTabViewModel homeTab,
        SongState? savedState,
        bool rememberLayout,
        VideoPlayerType defaultVideoPlayer)
    {
        if (rememberLayout && savedState != null)
        {
            if (savedState.IsHomeTabSelected == true)
                return homeTab;

            if (savedState.SelectedTabMediaId is { } savedMediaId)
            {
                var match = SongTabViewModels.FirstOrDefault(t => t.Media?.Id == savedMediaId && !t.IsDocked);
                if (match != null)
                    return match;
            }
        }

        var preferredVideo = SongTabViewModels.FirstOrDefault(t => !t.IsDocked && defaultVideoPlayer switch
        {
            VideoPlayerType.YouTube => t.ViewModel is YouTubeVideoPlayerViewModel,
            VideoPlayerType.Local => t.ViewModel is LocalVideoPlayerViewModel,
            _ => false
        });

        return preferredVideo
               ?? SongTabViewModels.FirstOrDefault(t => t != homeTab && !t.IsDocked)
               ?? homeTab;
    }

    private async Task AddMediaTabAsync(MediaBase media)
    {
        if (_currentSong == null)
            return;

        _currentSong.Media.Add(media);

        var tabVm = CreateSongTabViewModelFromMedia(media, savedTablatureState: null);
        if (tabVm != null)
        {
            if (tabVm.ViewModel is IVideoPlayerViewModel videoVm)
                videoVm.ConfigureInitialState(savedState: null, isInitiallySelectedTab: true);

            SongTabViewModels.Add(tabVm);
            SelectedTab = tabVm;
        }

        await SaveCurrentSongAsync();
    }

    /// <summary>
    /// Saves the current song, reporting a failure to the user instead of throwing. The change is
    /// already applied in memory, so the next successful save still persists it.
    /// </summary>
    /// <returns>Whether the song was saved.</returns>
    private async Task<bool> SaveCurrentSongAsync(string? successMessage = null)
    {
        if (_currentSong == null)
            return false;

        try
        {
            await _songDataService.SaveSongAsync(_currentSong);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to save the song.", ex);
            return false;
        }

        if (successMessage != null)
            _notificationService.ShowSuccess(successMessage);

        return true;
    }

    private SongTabViewModel? CreateSongTabViewModelFromMedia(MediaBase songMedia, TablatureMediaState? savedTablatureState)
    {
        if (_currentSong == null)
            return null;

        var tabVm = new SongTabViewModel
        {
            Media = songMedia,
            Title = songMedia.Title
        };
        tabVm.CloseCommand = ReactiveCommand.Create(() =>
        {
            if (tabVm.Media != null)
                ConfirmAndCloseTab(tabVm.Media);
        });
        tabVm.CommitRenameCommand = ReactiveCommand.CreateFromTask<SongTabViewModel>(CommitTabRenameAsync);
        tabVm.CancelRenameCommand = ReactiveCommand.Create<SongTabViewModel>(CancelTabRename);

        tabVm.ViewModel = songMedia switch
        {
            VideoMediaBase videoMedia => CreateAndWireVideoPlayer(videoMedia, tabVm),
            TablatureMedia tablatureMedia => CreateTablatureDisplayViewModel(tablatureMedia, savedTablatureState, tabVm),
            _ => null
        };

        if (tabVm.ViewModel == null)
        {
            tabVm.Dispose();
            return null;
        }

        return tabVm;
    }

    private ViewModelBase CreateAndWireVideoPlayer(VideoMediaBase videoMedia, SongTabViewModel tab)
    {
        var playerDisposables = new CompositeDisposable();
        tab.PlayerDisposables.Disposable = playerDisposables;

        ViewModelBase playerVm;
        if (videoMedia is YouTubeVideoMedia ytMedia)
        {
            var ytVideoVm = _youTubeVideoPlayerVmFactory();
            ytVideoVm.Song = _currentSong;
            ytVideoVm.Media = ytMedia;

            ytVideoVm.DownloadRequested
                .Where(_ => !string.IsNullOrWhiteSpace(ytMedia.YouTubeUrl))
                .Subscribe(_ => ShowVideoDownloadModal(ytMedia, tab, ytMedia.YouTubeUrl!))
                .DisposeWith(playerDisposables);

            playerVm = ytVideoVm;
        }
        else if (videoMedia is LocalVideoMedia localMedia && localMedia.UseYouTubePlayer && localMedia.HasYouTubeSource)
        {
            var ytVideoVm = _youTubeVideoPlayerVmFactory();
            ytVideoVm.Song = _currentSong;
            ytVideoVm.Media = localMedia;
            playerVm = ytVideoVm;
        }
        else if (videoMedia is LocalVideoMedia localVideoMedia)
        {
            var localVm = _localVideoPlayerVmFactory();
            localVm.Song = _currentSong;
            localVm.Media = localVideoMedia;

            localVm.SwitchToYouTubeRequested
                .Select(_ => Observable.FromAsync(() => ToggleVideoSourceAsync(tab)))
                .Concat()
                .Subscribe()
                .DisposeWith(playerDisposables);

            playerVm = localVm;
        }
        else
        {
            throw new NotSupportedException($"Unsupported video media type: {videoMedia.GetType().Name}");
        }

        if (playerVm is IVideoPlayerViewModel videoPlayerVm)
        {
            videoPlayerVm.MediaControlsViewModel.ToggleLoopSectionsPanelCommand
                .Select(_ => SidebarPanel.Loops)
                .InvokeCommand(SelectSidebarPanelCommand)
                .DisposeWith(playerDisposables);
        }

        return playerVm;
    }

    private TablatureDisplayViewModel CreateTablatureDisplayViewModel(
        TablatureMedia tablatureMedia,
        TablatureMediaState? savedState,
        SongTabViewModel tab)
    {
        var tablatureVm = _tablatureDisplayVmFactory();
        tablatureVm.Load(_currentSong!, tablatureMedia, savedState);

        tablatureVm.ExtractFromVideoRequested
            .Subscribe(_ => ShowTablatureExtractionModal(
                initialVideo: ActiveVideoTab?.Media as VideoMediaBase
                              ?? _currentSong?.Media.OfType<VideoMediaBase>().FirstOrDefault(),
                initialDestination: tablatureMedia))
            .DisposeWith(tab.Disposables);

        tablatureVm.ToggleSplitRequested
            .Subscribe(_ => ToggleSplitForTablature(tab))
            .DisposeWith(tab.Disposables);

        tablatureVm.SeekVideoRequested
            .Subscribe(seconds => SeekSyncedVideoForTablature(tab, seconds))
            .DisposeWith(tab.Disposables);

        return tablatureVm;
    }

    private void SyncTablatureSourceVideoAvailability()
    {
        var hasVideos = VideoTabViewModels.Count > 0;
        foreach (var tab in SongTabViewModels)
        {
            if (tab.ViewModel is TablatureDisplayViewModel tablatureVm)
            {
                tablatureVm.HasSourceVideos = hasVideos;
                tablatureVm.CanToggleSplitView = hasVideos;
            }
        }
    }

    private void SyncAllTablatureVideoBindings()
    {
        foreach (var tab in SongTabViewModels)
        {
            if (tab.IsTablature)
                SyncTablatureVideoBinding(tab);
        }
    }

    private void SyncTablatureVideoBinding(SongTabViewModel tablatureTab)
    {
        if (tablatureTab.Media is not TablatureMedia tablatureMedia
            || tablatureTab.ViewModel is not TablatureDisplayViewModel tablatureVm)
        {
            return;
        }

        tablatureVm.CanToggleSplitView = VideoTabViewModels.Count > 0;
        tablatureVm.IsDockedInSplit = tablatureTab == SecondaryTab;

        var resolvedVideo = TablatureSourceVideoResolver.ResolveVideoTab(
            tablatureMedia.ExtractionMetadata,
            VideoTabViewModels,
            ActiveVideoTab);

        tablatureVm.SetSyncedVideoPlayer(resolvedVideo?.ViewModel as IMediaPlayerAdapter, resolvedVideo?.Title);
    }

    private void AutoBindActiveVideoForTablature(SongTabViewModel tablatureTab)
    {
        if (tablatureTab.Media is not TablatureMedia tablatureMedia)
            return;

        var resolvedVideo = TablatureSourceVideoResolver.ResolveVideoTab(
            tablatureMedia.ExtractionMetadata,
            VideoTabViewModels,
            ActiveVideoTab);

        if (resolvedVideo == null)
            return;

        if (ActiveVideoTab == null || (ActiveVideoTab != resolvedVideo && !IsActiveVideoPlaying))
            ActiveVideoTab = resolvedVideo;
    }

    private void ToggleSplitForTablature(SongTabViewModel tablatureTab)
    {
        if (SecondaryTab == tablatureTab)
        {
            SetSecondaryTab(null);
            PersistDockedTab();
            return;
        }

        if (tablatureTab.Media is TablatureMedia tablatureMedia)
        {
            var resolvedVideo = TablatureSourceVideoResolver.ResolveVideoTab(
                tablatureMedia.ExtractionMetadata,
                VideoTabViewModels,
                ActiveVideoTab);

            if (resolvedVideo != null)
            {
                ActiveVideoTab = resolvedVideo;
                if (SelectedTab == tablatureTab)
                    SelectedTab = resolvedVideo;
            }
        }

        DockTab(tablatureTab);
    }

    private void SeekSyncedVideoForTablature(SongTabViewModel tablatureTab, double seconds)
    {
        if (tablatureTab.Media is not TablatureMedia tablatureMedia)
            return;

        var resolvedVideo = TablatureSourceVideoResolver.ResolveVideoTab(
            tablatureMedia.ExtractionMetadata,
            VideoTabViewModels,
            ActiveVideoTab);

        if (resolvedVideo?.ViewModel is not IMediaPlayerAdapter adapter)
            return;

        ActiveVideoTab = resolvedVideo;
        adapter.SeekTo(TimeSpan.FromSeconds(Math.Max(0, seconds)));
    }

    private void ShowTablatureExtractionModalForTab(SongTabViewModel tab)
    {
        if (tab.Media is VideoMediaBase videoMedia)
            ShowTablatureExtractionModal(initialVideo: videoMedia, initialDestination: null);
    }

    private void ShowTablatureExtractionModal(VideoMediaBase? initialVideo, TablatureMedia? initialDestination)
    {
        if (_currentSong == null || _tablatureExtractionModalFactory == null)
            return;

        if (!_currentSong.Media.OfType<VideoMediaBase>().Any())
        {
            _notificationService.ShowWarning("Add a local or YouTube video to this song first.");
            return;
        }

        var modalVm = _tablatureExtractionModalFactory(
            _currentSong,
            initialVideo,
            initialDestination,
            SaveExtractedTablatureAsync);

        _modalService.ShowModal(modalVm);
    }

    private async Task SaveExtractedTablatureAsync(TablatureExtractionSaveResult result)
    {
        if (_currentSong == null || result.Pages.Count == 0)
            return;

        var savedIds = new List<Guid>(result.Pages.Count);
        var pageSyncInfos = new List<TablaturePageSyncInfo>(result.Pages.Count);

        try
        {
            foreach (var page in result.Pages)
            {
                var imageId = Guid.NewGuid();
                await _imageStorageService.SaveImageAsync(page.PngBytes, imageId);
                savedIds.Add(imageId);
                pageSyncInfos.Add(new TablaturePageSyncInfo(imageId, page.LineSyncInfos));
            }
        }
        catch
        {
            foreach (var orphanId in savedIds)
                _imageStorageService.DeleteImage(orphanId);

            throw;
        }

        var addedMetadata = new TablatureExtractionMetadata(
            result.SourceVideoMediaId,
            result.SourceYouTubeUrl,
            pageSyncInfos);

        var pageLabel = savedIds.Count == 1 ? "page" : "pages";

        if (result.TargetMedia == null)
        {
            var newTab = new TablatureMedia
            {
                Title = result.NewTabTitle,
                ImageIds = new ObservableCollection<Guid>(savedIds),
                ExtractionMetadata = addedMetadata
            };

            await AddMediaTabAsync(newTab);
            _notificationService.ShowSuccess($"Extracted {savedIds.Count} tablature {pageLabel}.");
            return;
        }

        foreach (var id in savedIds)
            result.TargetMedia.ImageIds.Add(id);

        result.TargetMedia.ExtractionMetadata = TablatureExtractionMetadata.Merge(
            result.TargetMedia.ExtractionMetadata,
            addedMetadata);

        await SaveCurrentSongAsync($"Appended {savedIds.Count} tablature {pageLabel}.");

        var existingTab = SongTabViewModels.FirstOrDefault(t => t.Media == result.TargetMedia);
        if (existingTab?.ViewModel is TablatureDisplayViewModel tablatureVm)
        {
            await tablatureVm.AppendPagesAsync(savedIds);
            SyncTablatureVideoBinding(existingTab);
        }
    }

    private static VideoMediaState? CaptureAndPauseVideoPlayer(SongTabViewModel tab)
    {
        if (tab.ViewModel is not IVideoPlayerViewModel videoVm)
            return null;

        if (videoVm is IMediaPlayerAdapter adapter)
            adapter.Pause();

        var state = new VideoMediaState();
        videoVm.CaptureState(state);
        return state.IsEmpty ? null : state;
    }

    private async Task ToggleVideoSourceAsync(SongTabViewModel tab)
    {
        if (_currentSong == null || tab.Media is not LocalVideoMedia { HasYouTubeSource: true } localMedia)
            return;

        var capturedState = CaptureAndPauseVideoPlayer(tab);
        localMedia.UseYouTubePlayer = !localMedia.UseYouTubePlayer;

        var oldVm = tab.ViewModel;
        tab.PlayerDisposables.Disposable = null;
        oldVm?.Dispose();

        var newVm = CreateAndWireVideoPlayer(localMedia, tab);
        if (newVm is IVideoPlayerViewModel newVideoVm)
            newVideoVm.ConfigureInitialState(capturedState, isInitiallySelectedTab: false);

        tab.ViewModel = newVm;
        await SaveCurrentSongAsync();
    }

    private void OpenYouTubeUrl(SongTabViewModel tab)
    {
        var url = tab.YouTubeUrl;
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            if (!ShellIntegration.OpenUrl(url))
                _notificationService.ShowWarning("This tab does not have a valid YouTube URL.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to open YouTube URL in your browser.", ex);
        }
    }

    private EditSongModalViewModel CreateEditSongViewModel(Song song)
    {
        var editSongVm = new EditSongModalViewModel(song, _tagManagementService.GetCurrentTags(), showNotes: false)
        {
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        editSongVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            editSongVm.ApplyChanges();
            Title = song.Title;
            Artist = song.Artist ?? string.Empty;

            // Left open on failure so the user can retry.
            if (await SaveCurrentSongAsync("Song saved."))
                _modalService.CloseModal();
        });

        return editSongVm;
    }

    private async Task CommitTabRenameAsync(SongTabViewModel tab)
    {
        if (!tab.IsRenaming)
            return;

        var newName = tab.EditingName?.Trim();
        tab.IsRenaming = false;

        if (string.IsNullOrWhiteSpace(newName) || newName == tab.Title)
            return;

        tab.Title = newName;
        if (tab.Media != null)
        {
            tab.Media.Title = newName;
            await SaveCurrentSongAsync();
        }
    }

    private void CancelTabRename(SongTabViewModel tab)
    {
        tab.IsRenaming = false;
        tab.EditingName = tab.Title;
    }

    public void MoveTab(SongTabViewModel tab, int targetMediaIndex)
    {
        if (tab.Media == null || _currentSong == null)
            return;

        var sourceIdx = SongTabViewModels.IndexOf(tab);
        var mediaSourceTabIdx = MediaTabViewModels.IndexOf(tab);
        if (sourceIdx < 0 || mediaSourceTabIdx < 0)
            return;

        var firstMediaIdx = -1;
        for (var i = 0; i < SongTabViewModels.Count; i++)
        {
            if (SongTabViewModels[i].Media != null)
            {
                firstMediaIdx = i;
                break;
            }
        }

        if (firstMediaIdx < 0)
            return;

        var clampedMediaTargetIdx = Math.Clamp(targetMediaIndex, 0, MediaTabViewModels.Count - 1);
        var clampedTargetIdx = Math.Clamp(firstMediaIdx + clampedMediaTargetIdx, firstMediaIdx, SongTabViewModels.Count - 1);
        if (sourceIdx == clampedTargetIdx)
            return;

        // Preserve the active tab — TabStrip resets SelectedItem on CollectionChanged.
        var previousSelected = SelectedTab;
        _isReorderingTabs = true;
        try
        {
            SongTabViewModels.Move(sourceIdx, clampedTargetIdx);
            MediaTabViewModels.Move(mediaSourceTabIdx, clampedMediaTargetIdx);
        }
        finally
        {
            _isReorderingTabs = false;
        }
        SelectedTab = previousSelected;
        SelectedMediaTab = previousSelected is { IsHome: false } ? previousSelected : null;

        var mediaSourceIdx = _currentSong.Media.IndexOf(tab.Media);
        if (mediaSourceIdx < 0)
            return;

        var mediaTargetIdx = SongTabViewModels.Take(clampedTargetIdx).Count(t => t.Media != null);
        if (mediaSourceIdx != mediaTargetIdx && mediaTargetIdx < _currentSong.Media.Count)
        {
            _currentSong.Media.Move(mediaSourceIdx, mediaTargetIdx);
            _ = SaveCurrentSongAsync();
        }
    }

    private void ConfirmAndCloseTab(MediaBase media)
    {
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete the \"{media.Title}\" tab?",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                await CloseTabAsync(media);
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private async Task CloseTabAsync(MediaBase media)
    {
        if (_currentSong == null)
            return;

        if (media is VideoMediaBase videoMedia && videoMedia.LinkedMediaId.HasValue)
            _mediaLinkService.Unlink(videoMedia, _currentSong);

        _currentSong.Media.Remove(media);
        _songStateService.RemoveMediaState(_currentSong.Id, media.Id);
        var saved = await SaveCurrentSongAsync();

        var tabVm = SongTabViewModels.FirstOrDefault(t => t.Media == media);
        if (tabVm == null)
            return;

        // Disposing first stops the player and detaches it from the view before the tab goes.
        tabVm.Dispose();
        SongTabViewModels.Remove(tabVm);
        SelectedTab = SongTabViewModels.FirstOrDefault();

        if (!saved)
            return;

        // The file is only removed once the saved song no longer references it, and once VLC has
        // released it, which finishes in the background after disposal.
        if (media is LocalVideoMedia localVideo)
        {
            if (tabVm.ViewModel is LocalVideoPlayerViewModel localPlayer)
                await localPlayer.PlayerReleased;

            try
            {
                _videoStorageService.DeleteVideo(localVideo.VideoId);
            }
            catch (Exception ex)
            {
                _notificationService.ShowError("The tab was removed, but its video file could not be deleted.", ex);
            }
        }
        else if (media is TablatureMedia tablature)
        {
            foreach (var imageId in tablature.ImageIds.Distinct())
            {
                try
                {
                    _imageStorageService.DeleteImage(imageId);
                }
                catch (Exception ex)
                {
                    _notificationService.ShowError("The tab was removed, but one of its image files could not be deleted.", ex);
                }
            }
        }
    }

    public Task ReleaseVideoPlayersAsync()
    {
        var releaseTasks = SongTabViewModels
            .Select(t => t.ViewModel)
            .OfType<LocalVideoPlayerViewModel>()
            .ToList();

        DisposeSongTabViewModels();

        return Task.WhenAll(releaseTasks.Select(p => p.PlayerReleased));
    }

    private void ShowVideoDownloadModal(YouTubeVideoMedia sourceMedia, SongTabViewModel sourceTab, string videoUrl)
    {
        // Cancelling abandons an in-flight download too, which also stops it from later closing
        // whatever modal happens to be open by then.
        var cancellation = new CancellationTokenSource();

        var downloadModalVm = new YouTubeDownloadModalViewModel(
            videoUrl,
            _youTubeVideoDownloaderService,
            _settingsService.Current.DefaultDownloadQuality)
        {
            CancelCommand = ReactiveCommand.Create(() =>
            {
                cancellation.Cancel();
                _modalService.CloseModal();
            })
        };

        var canConfirm = downloadModalVm.WhenAnyValue(
            x => x.SelectedVideoStream,
            x => x.SelectedAudioStream,
            x => x.IsDownloading,
            x => x.IsLoadingData,
            (video, audio, isDownloading, isLoading) => video != null && audio != null && !isDownloading && !isLoading);

        downloadModalVm.ConfirmCommand = ReactiveCommand.CreateFromTask(
            () => DownloadVideoAsync(sourceMedia, sourceTab, videoUrl, downloadModalVm, cancellation.Token),
            canConfirm);

        _modalService.ShowModal(downloadModalVm);
    }

    private async Task DownloadVideoAsync(
        YouTubeVideoMedia sourceMedia,
        SongTabViewModel sourceTab,
        string videoUrl,
        YouTubeDownloadModalViewModel downloadModalVm,
        CancellationToken cancellationToken)
    {
        if (downloadModalVm.SelectedVideoStream?.Stream is not { } videoStream
            || downloadModalVm.SelectedAudioStream?.Stream is not { } audioStream)
            return;

        downloadModalVm.IsDownloading = true;
        var progress = new Progress<double>(p => downloadModalVm.DownloadProgress = p * 100);
        var newVideoId = Guid.NewGuid();

        try
        {
            await _youTubeVideoDownloaderService.DownloadAndMuxVideoAsync(
                videoStream, audioStream, newVideoId, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The cancel command already closed the modal.
            return;
        }
        catch (Exception ex)
        {
            _modalService.CloseModal();
            _notificationService.ShowError($"Failed to download the video: {ex.Message}", ex);
            return;
        }

        _modalService.CloseModal();
        _notificationService.ShowSuccess("Video successfully downloaded!");

        var localMedia = VideoMediaConverter.ConvertYouTubeToLocal(
            sourceMedia,
            newVideoId,
            videoUrl,
            videoTitle: downloadModalVm.VideoTitle,
            videoQualityLabel: videoStream.VideoQuality.Label,
            videoWidth: videoStream.VideoResolution.Width,
            videoHeight: videoStream.VideoResolution.Height,
            frameRate: videoStream.VideoQuality.Framerate,
            videoCodec: videoStream.VideoCodec,
            audioCodec: audioStream.AudioCodec,
            audioBitrateKbps: (int)Math.Round(audioStream.Bitrate.KiloBitsPerSecond));

        if (_currentSong == null || !SongTabViewModels.Contains(sourceTab))
        {
            await AddMediaTabAsync(localMedia);
            return;
        }

        var capturedState = CaptureAndPauseVideoPlayer(sourceTab);

        var mediaIndex = _currentSong.Media.IndexOf(sourceMedia);
        if (mediaIndex >= 0)
            _currentSong.Media[mediaIndex] = localMedia;
        else
            _currentSong.Media.Add(localMedia);

        var oldVm = sourceTab.ViewModel;
        sourceTab.PlayerDisposables.Disposable = null;
        oldVm?.Dispose();

        sourceTab.Media = localMedia;
        sourceTab.Title = localMedia.Title;

        var newVm = CreateAndWireVideoPlayer(localMedia, sourceTab);
        if (newVm is IVideoPlayerViewModel newVideoVm)
            newVideoVm.ConfigureInitialState(capturedState, isInitiallySelectedTab: false);

        sourceTab.ViewModel = newVm;
        SelectedTab = sourceTab;
        ActiveVideoTab = sourceTab;

        await SaveCurrentSongAsync();
    }

    private void DisposeSongTabViewModels()
    {
        foreach (var tab in SongTabViewModels)
        {
            tab.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeSongTabViewModels();
            _navigateBackSubject.Dispose();
        }
        base.Dispose(disposing);
    }
}