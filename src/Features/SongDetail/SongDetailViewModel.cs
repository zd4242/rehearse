using System.Collections.ObjectModel;
using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Core.Input;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Features.Shared.Modals.EditSong;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using Rehearse.Features.SongDetail.Tabs;
using Rehearse.Features.SongDetail.Tabs.HomeTab;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using static Rehearse.Features.SongDetail.Tabs.TablatureDisplay.TablatureDisplayViewModel;

namespace Rehearse.Features.SongDetail;

public class SongDetailViewModel : ViewModelBase
{
    private static readonly int _lastPracticedUpdateDelaySeconds = 5;

    [Reactive] public string? Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string? LastPracticedText { get; set; }
    [Reactive] public string? Notes { get; set; }
    [Reactive] public bool IsNotesVisible { get; set; }
    [Reactive] public bool HasInitialized { get; set; }

    [Reactive] public ObservableCollection<SongTabViewModel> SongTabViewModels { get; set; } = [];
    [Reactive] public SongTabViewModel? SelectedTab { get; set; }

    // Mirror of SongTabViewModels used exclusively by the content-area ItemsControl.
    // Receives Add/Remove/Clear but NEVER Move events — this prevents ItemsControl from
    // detaching and re-attaching video-player containers during a tab reorder, which would
    // disrupt WebView2 and VLC native HWND rendering.
    public ObservableCollection<SongTabViewModel> SongTabViewModelsForContent { get; } = [];

    public ICommand NavigateBackCommand { get; }
    public ICommand ToggleNotesCommand { get; }
    public ICommand SaveNotesCommand { get; }
    public ICommand EditSongCommand { get; }

    private readonly Subject<Unit> _navigateBackSubject;
    public IObservable<Unit> NavigateBack => _navigateBackSubject;

    private readonly IImageStorageService _imageStorageService;
    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IModalService _modalService;
    private readonly ITagManagementService _tagManagementService;
    private readonly IYouTubeVideoDownloaderService _youTubeVideoDownloaderService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly Func<TablatureDisplayViewModel> _tablatureDisplayVmFactory;
    private readonly Func<YouTubeVideoPlayerViewModel> _youTubeVideoPlayerVmFactory;
    private readonly Func<LocalVideoPlayerViewModel> _localVideoPlayerVmFactory;

    private readonly Func<IObserver<MediaBase>, HomeTabViewModel> _homeTabVmFactory;
    private Song? _currentSong;

    public SongDetailViewModel(
        IImageStorageService imageStorageService,
        ISongDataService songDataService,
        INotificationService notificationService,
        ILoggingService loggingService,
        IModalService modalService,
        ITagManagementService tagManagementService,
        IYouTubeVideoDownloaderService youTubeVideoDownloaderService,
        IHotkeyService hotkeyService,
        IVideoStorageService videoStorageService,
        Func<TablatureDisplayViewModel> tablatureDisplayVmFactory,
        Func<YouTubeVideoPlayerViewModel> youTubeVideoPlayerVmFactory,
        Func<LocalVideoPlayerViewModel> localVideoPlayerVmFactory,
        Func<IObserver<MediaBase>, HomeTabViewModel> homeTabVmFactory)
    {
        _imageStorageService = imageStorageService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _loggingService = loggingService;
        _modalService = modalService;
        _tagManagementService = tagManagementService;
        _youTubeVideoDownloaderService = youTubeVideoDownloaderService;
        _videoStorageService = videoStorageService;
        _tablatureDisplayVmFactory = tablatureDisplayVmFactory;
        _youTubeVideoPlayerVmFactory = youTubeVideoPlayerVmFactory;
        _localVideoPlayerVmFactory = localVideoPlayerVmFactory;
        _homeTabVmFactory = homeTabVmFactory;

        _navigateBackSubject = new Subject<Unit>();
        _navigateBackSubject.DisposeWith(Disposables);
        NavigateBackCommand = ReactiveCommand.Create(() =>
        {
            _navigateBackSubject.OnNext(Unit.Default);
        });

        ToggleNotesCommand = ReactiveCommand.Create(() =>
        {
            IsNotesVisible = !IsNotesVisible;
            HasInitialized = true;
        });

        SaveNotesCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_currentSong != null && Notes != null)
            {
                _currentSong.Notes = Notes;
                await _songDataService.SaveSongAsync(_currentSong);
            }
        });

        EditSongCommand = ReactiveCommand.Create(() =>
        {
            if (_currentSong != null)
                _modalService.ShowModal(CreateEditSongViewModel(_currentSong));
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
            })
            .DisposeWith(Disposables);

        // Keep the content-area mirror collection in sync with the tab collection, but
        // intentionally skip Move events so the ItemsControl visual tree never rearranges.
        SongTabViewModels.CollectionChanged += (_, args) =>
        {
            switch (args.Action)
            {
                case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
                    if (args.NewItems != null)
                        foreach (SongTabViewModel item in args.NewItems)
                            SongTabViewModelsForContent.Add(item);
                    break;
                case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
                    if (args.OldItems != null)
                        foreach (SongTabViewModel item in args.OldItems)
                            SongTabViewModelsForContent.Remove(item);
                    break;
                case System.Collections.Specialized.NotifyCollectionChangedAction.Reset:
                    SongTabViewModelsForContent.Clear();
                    break;
                // Move: intentionally not mirrored — keeps video-player containers stable.
            }
        };

        SetUpHotkeys(hotkeyService);
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // Tab containers are only hidden when deselected, so their hotkeys stay registered.
            // Publishing the selection lets the service pick the registration the user can see.
            this.WhenAnyValue(x => x.SelectedTab)
                .Subscribe(selected => hotkeyService.ActiveScope = selected?.ViewModel)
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
        });
    }

    private void CycleSelectedTab(int offset)
    {
        var tabCount = SongTabViewModels.Count;
        if (tabCount < 2 || SelectedTab == null)
            return;

        var currentIndex = SongTabViewModels.IndexOf(SelectedTab);
        if (currentIndex < 0)
            return;

        SelectedTab = SongTabViewModels[((currentIndex + offset) % tabCount + tabCount) % tabCount];
    }

    public void LoadSong(Song song)
    {
        _currentSong = song;
        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
        LastPracticedText = $"Last practiced: {song.LastPracticed:MMMM d, yyyy}";
        Notes = song.Notes;
        HasInitialized = false;
        IsNotesVisible = false;

        DisposeSongTabViewModels();
        SongTabViewModels.Clear();

        var addNewTabSubject = new Subject<MediaBase>().DisposeWith(Disposables);
        addNewTabSubject.Subscribe(media =>
        {
            if (_currentSong == null)
                return;

            _currentSong.Media.Add(media);
            var tabVm = CreateSongTabViewModelFromMedia(media);
            if (tabVm != null)
            {
                SongTabViewModels.Add(tabVm);
                SelectedTab = tabVm;
            }

            _songDataService.SaveSongAsync(_currentSong);
        }).DisposeWith(Disposables);

        var homeTab = new SongTabViewModel
        {
            Title = "+",
            Media = null,
            ViewModel = _homeTabVmFactory(addNewTabSubject)
        };
        SongTabViewModels.Add(homeTab);

        foreach (var media in song.Media)
        {
            var tabVm = CreateSongTabViewModelFromMedia(media);
            if (tabVm != null)
                SongTabViewModels.Add(tabVm);
        }

        SelectedTab = SongTabViewModels.Count > 1 ? SongTabViewModels[1] : homeTab;

        Observable.Timer(TimeSpan.FromSeconds(_lastPracticedUpdateDelaySeconds), RxApp.TaskpoolScheduler)
                .Subscribe(async _ => await UpdateSongLastPracticed(song))
                .DisposeWith(Disposables);
    }

    private SongTabViewModel? CreateSongTabViewModelFromMedia(MediaBase songMedia)
    {
        ViewModelBase? viewModel = null;
        string title = songMedia.Title;

        switch (songMedia)
        {
            case YouTubeVideoMedia videoMedia:
                var ytVideoVm = _youTubeVideoPlayerVmFactory();
                ytVideoVm.Song = _currentSong;
                ytVideoVm.Media = videoMedia;

                ytVideoVm.DownloadRequested
                    .ObserveOn(RxApp.MainThreadScheduler)
                    .Subscribe(_ =>
                    {
                        if (videoMedia.YouTubeUrl != null)
                        {
                            HandleVideoDownloadRequest(videoMedia.YouTubeUrl);
                        }
                    })
                    .DisposeWith(Disposables);

                viewModel = ytVideoVm;
                break;

            case TablatureMedia tablatureMedia:
                viewModel = CreateTablatureDisplayViewModel(tablatureMedia);
                break;

            case LocalVideoMedia localVideoMedia:
                var localVm = _localVideoPlayerVmFactory();
                localVm.Song = _currentSong;
                localVm.Media = localVideoMedia;
                viewModel = localVm;
                break;
        }

        if (viewModel == null)
            return null;

        var tabVm = new SongTabViewModel
        {
            Media = songMedia,
            ViewModel = viewModel,
            Title = songMedia.Title,
            CloseCommand = ReactiveCommand.Create(() => ConfirmAndCloseTab(songMedia))
        };
        tabVm.CommitRenameCommand = ReactiveCommand.CreateFromTask<SongTabViewModel>(CommitTabRenameAsync);
        tabVm.CancelRenameCommand = ReactiveCommand.Create<SongTabViewModel>(CancelTabRename);

        viewModel.DisposeWith(Disposables);
        return tabVm;
    }

    private TablatureDisplayViewModel? CreateTablatureDisplayViewModel(TablatureMedia tablatureMedia)
    {
        var tablatureVm = _tablatureDisplayVmFactory();

        // Subscribe to all TablatureDisplay events
        tablatureVm.ImageReordered.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                var imageId = tablatureMedia.ImageIds[args.OldIndex];
                tablatureMedia.ImageIds.RemoveAt(args.OldIndex);
                tablatureMedia.ImageIds.Insert(args.NewIndex, imageId);
                await _songDataService.SaveSongAsync(_currentSong);
            }
        }).DisposeWith(Disposables);

        tablatureVm.ImageDeleted.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                tablatureMedia.ImageIds.RemoveAt(args.Index);
                await _songDataService.SaveSongAsync(_currentSong);
                _imageStorageService.DeleteImage(args.ImageId, "png");
            }
        }).DisposeWith(Disposables);

        tablatureVm.ImageAddRequested.Subscribe(async args =>
        {
            await HandleImageAddRequested(args, tablatureMedia, tablatureVm);
        }).DisposeWith(Disposables);

        // Load images for this tab
        Observable.Start(() =>
                tablatureMedia.ImageIds.Select(id => (id, _imageStorageService.LoadImage(id, "png"))),
                RxApp.TaskpoolScheduler)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tablatureVm.LoadImages)
            .DisposeWith(Disposables);

        return tablatureVm;
    }

    private EditSongModalViewModel CreateEditSongViewModel(Song song)
    {
        var editSongVm = new EditSongModalViewModel(song, _tagManagementService.GetCurrentTags(), showNotes: false)
        {
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        editSongVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                editSongVm.ApplyChanges();
                await _songDataService.SaveSongAsync(song);

                Title = song.Title;
                Artist = song.Artist ?? string.Empty;

                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to save changes: {ex.Message}");
                _loggingService.Error("Failed to save song changes", ex);
            }
        });

        return editSongVm;
    }

    private async Task UpdateSongLastPracticed(Song song)
    {
        song.LastPracticed = DateTime.Now;
        await _songDataService.SaveSongAsync(song, showSuccessNotification: false);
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
        if (tab.Media != null && _currentSong != null)
        {
            tab.Media.Title = newName;
            await _songDataService.SaveSongAsync(_currentSong);
        }
    }

    private void CancelTabRename(SongTabViewModel tab)
    {
        tab.IsRenaming = false;
        tab.EditingName = tab.Title;
    }

    public void ReorderTab(SongTabViewModel source, SongTabViewModel target, bool insertBefore)
    {
        if (source.Media == null || target.Media == null || _currentSong == null || source == target)
            return;

        var sourceIdx = SongTabViewModels.IndexOf(source);
        var targetIdx = SongTabViewModels.IndexOf(target);
        if (sourceIdx < 0 || targetIdx < 0)
            return;

        // Move(fromIdx, toIdx) removes the item first, so toIdx is in the post-removal array.
        // If source precedes target, removing source shifts target down by one.
        var toIdx = insertBefore
            ? (sourceIdx < targetIdx ? targetIdx - 1 : targetIdx)
            : (sourceIdx < targetIdx ? targetIdx : targetIdx + 1);

        if (sourceIdx != toIdx)
        {
            // Preserve the active tab — TabStrip resets SelectedItem on CollectionChanged.
            var previousSelected = SelectedTab;
            SongTabViewModels.Move(sourceIdx, toIdx);
            SelectedTab = previousSelected;
        }

        var mediaSourceIdx = _currentSong.Media.IndexOf(source.Media);
        var mediaTargetIdx = _currentSong.Media.IndexOf(target.Media);
        if (mediaSourceIdx < 0 || mediaTargetIdx < 0)
            return;

        var mediaToIdx = insertBefore
            ? (mediaSourceIdx < mediaTargetIdx ? mediaTargetIdx - 1 : mediaTargetIdx)
            : (mediaSourceIdx < mediaTargetIdx ? mediaTargetIdx : mediaTargetIdx + 1);

        if (mediaSourceIdx != mediaToIdx)
        {
            _currentSong.Media.Move(mediaSourceIdx, mediaToIdx);
            _ = _songDataService.SaveSongAsync(_currentSong);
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
                if (_currentSong != null)
                {
                    // 1. Remove from data model
                    _currentSong.Media.Remove(media);
                    await _songDataService.SaveSongAsync(_currentSong);

                    // 2. Find the ViewModel first
                    var tabVm = SongTabViewModels.FirstOrDefault(t => t.Media == media);

                    // 3. CRITICAL: Dispose the ViewModel BEFORE deleting the file.
                    // This forces VLC to stop and release the file handle.
                    if (tabVm != null)
                    {
                        tabVm.ViewModel?.Dispose();
                        SongTabViewModels.Remove(tabVm);
                        SelectedTab = SongTabViewModels.FirstOrDefault();
                    }

                    // 4. Now that the player is dead, delete the file
                    if (media is LocalVideoMedia localVideo)
                    {
                        try
                        {
                            // Optional: Small delay to allow OS to release the handle fully
                            await Task.Delay(100);
                            _videoStorageService.DeleteVideo(localVideo.VideoId);
                        }
                        catch (Exception ex)
                        {
                            _loggingService.Error($"Failed to delete video file {localVideo.VideoId}", ex);
                            // You might want to notify the user here if deletion fails, 
                            // though the tab is already gone from the UI.
                        }
                    }
                }
                _modalService.CloseModal();
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private async Task HandleImageAddRequested(ImageAddRequestEventArgs args, TablatureMedia tablatureMedia,
        TablatureDisplayViewModel tablatureVm)
    {
        if (_currentSong == null)
            return;

        try
        {
            // Create new image in storage
            var newImageId = Guid.NewGuid();
            await _imageStorageService.SaveImageAsync(args.ImageData, newImageId, "png");

            // Add to song
            tablatureMedia.ImageIds.Add(newImageId);
            await _songDataService.SaveSongAsync(_currentSong);

            // Add to viewer
            using var stream = new MemoryStream(args.ImageData);
            var bitmap = new Bitmap(stream);
            tablatureVm.AddImage(newImageId, bitmap);

            _notificationService.ShowSuccess("Image added successfully");
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to add new image", ex);
            _notificationService.ShowError("Failed to add image. Please try again.");
        }
    }

    private void HandleVideoDownloadRequest(string videoUrl)
    {
        try
        {
            // Create VM immediately with the URL
            var downloadModalVm = new YouTubeDownloadModalViewModel(videoUrl, _youTubeVideoDownloaderService)
            {
                CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
            };

            // Update CanExecute to also check if data has finished loading (IsLoadingData)
            var canConfirm = downloadModalVm.WhenAnyValue(
                x => x.SelectedVideoStream,
                x => x.SelectedAudioStream,
                x => x.IsDownloading,
                x => x.IsLoadingData, // Check loading state
                (v, a, d, l) => v != null && a != null && !d && !l);

            downloadModalVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                if (downloadModalVm.SelectedVideoStream == null || downloadModalVm.SelectedAudioStream == null)
                    return;

                downloadModalVm.IsDownloading = true;
                var progress = new Progress<double>(p => downloadModalVm.DownloadProgress = p * 100);

                var newVideoId = Guid.NewGuid();

                var videoTitle = downloadModalVm.Title.Replace("Download options for: ", "");

                var filePath = await _youTubeVideoDownloaderService.DownloadAndMuxVideoAsync(
                    downloadModalVm.SelectedVideoStream,
                    downloadModalVm.SelectedAudioStream,
                    newVideoId,
                    progress);

                downloadModalVm.IsDownloading = false;
                _modalService.CloseModal();

                if (filePath != null && _currentSong != null)
                {
                    _notificationService.ShowSuccess($"Video successfully downloaded!");

                    // 6. ADD: Create Local Media and Add Tab
                    var newLocalMedia = new LocalVideoMedia
                    {
                        Title = "Video (Local)",
                        VideoTitle = videoTitle,
                        VideoId = newVideoId
                    };

                    _currentSong.Media.Add(newLocalMedia);
                    await _songDataService.SaveSongAsync(_currentSong);

                    var tabVm = CreateSongTabViewModelFromMedia(newLocalMedia);
                    if (tabVm != null)
                    {
                        SongTabViewModels.Add(tabVm);
                        SelectedTab = tabVm; // Switch to new tab
                    }
                }
            }, canConfirm);

            _modalService.ShowModal(downloadModalVm);
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to handle video download request.", ex);
            _notificationService.ShowError($"An error occurred: {ex.Message}");
        }
    }

    private void DisposeSongTabViewModels()
    {
        foreach (var tab in SongTabViewModels)
        {
            tab.ViewModel?.Dispose();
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