using System.Collections.ObjectModel;
using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Components.Modals.Confirmation;
using Rehearse.Components.Modals.EditSong;
using Rehearse.Core;
using Rehearse.Features.TablatureDisplay;
using Rehearse.Features.VideoPlayer;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using static Rehearse.Features.TablatureDisplay.TablatureDisplayViewModel;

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
    [Reactive] public bool IsHomeTabSelected { get; set; }

    public ICommand? AddTabCommand { get; } // Called with TabType enum or similar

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
    private readonly Func<TablatureDisplayViewModel> _tablatureDisplayVmFactory;
    private readonly Func<VideoPlayerViewModel> _videoPlayerVmFactory;
    private Song? _currentSong;

    public SongDetailViewModel(
        IImageStorageService imageStorageService,
        ISongDataService songDataService,
        INotificationService notificationService,
        ILoggingService loggingService,
        IModalService modalService,
        ITagManagementService tagManagementService,
        Func<TablatureDisplayViewModel> tablatureDisplayVmFactory,
        Func<VideoPlayerViewModel> videoPlayerVmFactory)
    {
        _imageStorageService = imageStorageService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _loggingService = loggingService;
        _modalService = modalService;
        _tagManagementService = tagManagementService;
        _tablatureDisplayVmFactory = tablatureDisplayVmFactory;
        _videoPlayerVmFactory = videoPlayerVmFactory;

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

        AddTabCommand = ReactiveCommand.Create(() =>
        {
            if (_currentSong == null)
                return;

            var tablatureMedia = new TablatureMedia { Title = "New Tablature", ImageIds = [] };
            _currentSong.Media.Add(tablatureMedia);

            var tabVm = CreateSongTabViewModelFromMedia(tablatureMedia);
            if (tabVm != null)
            {
                SongTabViewModels.Add(tabVm);
                SelectedTab = tabVm;
            }

            // Optionally save the song
            _songDataService.SaveSongAsync(_currentSong);
        });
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

        // Clear existing tabs
        DisposeSongTabViewModels();
        SongTabViewModels.Clear();

        // Always add home tab
        var homeTab = new SongTabViewModel
        {
            Title = "Home",
            IsHomeTab = true,
            Media = null!, // No underlying tab model
            ViewModel = null
        };
        SongTabViewModels.Add(homeTab);

        // Create tabs from song data
        foreach (var media in song.Media)
        {
            var tabVm = CreateSongTabViewModelFromMedia(media);
            if (tabVm != null)
                SongTabViewModels.Add(tabVm);
        }

        SelectedTab = homeTab;

        // Update the "Last Practiced" property after a delay
        Observable.Timer(TimeSpan.FromSeconds(_lastPracticedUpdateDelaySeconds), RxApp.TaskpoolScheduler)
                .Subscribe(async _ => await UpdateSongLastPracticed(song))
                .DisposeWith(Disposables); // This timer gets cancelled when the user navigates back (and this VM is disposed)
    }

    // private void AddTab(SongMedia media)
    // {
    //     if (media is YouTubeVideoMedia youTubeVideoMedia)
    //     {

    //     }
    //     else if (media is TablatureMedia tablatureMedia)
    //     {
    //         // // Load any tablature images in the background
    //         // Observable.Start(() =>
    //         //         tablatureMedia.ImageIds.Select(id => (id, _imageStorageService.LoadImage(id, "png"))),
    //         //         RxApp.TaskpoolScheduler)
    //         //     .ObserveOn(RxApp.MainThreadScheduler)
    //         //     .Subscribe(TablatureDisplayViewModel.LoadImages)
    //         //     .DisposeWith(Disposables);
    //     }
    // }

    private SongTabViewModel? CreateSongTabViewModelFromMedia(SongMedia songMedia)
    {
        ViewModelBase? viewModel = null;
        string title = songMedia.Title;

        switch (songMedia)
        {
            case YouTubeVideoMedia videoMedia:
                var videoVm = _videoPlayerVmFactory();

                // Triggers observables within VM
                videoVm.Song = _currentSong;
                videoVm.YoutubeVideoMedia = videoMedia;

                viewModel = videoVm;
                break;

            case TablatureMedia tablatureMedia:
                viewModel = CreateTablatureDisplayViewModel(tablatureMedia);
                break;
        }

        if (viewModel == null)
            return null;

        var tabVm = new SongTabViewModel
        {
            Media = songMedia,
            ViewModel = viewModel,
            Title = songMedia.Title,
            IsHomeTab = false,
            CloseCommand = ReactiveCommand.Create(() => ConfirmAndCloseTab(songMedia))
        };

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

    // private async Task AddNewTab(TabType tabType)
    // {
    //     if (_currentSong == null) return;

    //     SongTab newTab = tabType switch
    //     {
    //         TabType.YouTubeVideo => new YouTubeVideoTab { Id = Guid.NewGuid() },
    //         TabType.Tablature => new TablatureTab { Id = Guid.NewGuid() },
    //         _ => throw new ArgumentException("Unknown tab type")
    //     };

    //     _currentSong.SongTabs.Add(newTab);
    //     await _songDataService.SaveSongAsync(_currentSong);

    //     var tabVm = CreateSongTabViewModel(newTab);
    //     if (tabVm != null)
    //     {
    //         SongTabViewModels.Add(tabVm);
    //         SelectedTab = tabVm;
    //     }
    // }

    private void ConfirmAndCloseTab(SongMedia media)
    {
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete the \"{media.Title}\" tab?",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                if (_currentSong != null)
                {
                    _currentSong.Media.Remove(media);
                    await _songDataService.SaveSongAsync(_currentSong);

                    var tabVm = SongTabViewModels.FirstOrDefault(t => t.Media == media);
                    if (tabVm != null)
                    {
                        tabVm.ViewModel?.Dispose();
                        SongTabViewModels.Remove(tabVm);
                        SelectedTab = SongTabViewModels.FirstOrDefault();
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