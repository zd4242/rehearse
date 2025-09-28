using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Components.Modals.EditSong;
using SongLibrary.Core;
using SongLibrary.Features.Components.Modals.EditSong;
using SongLibrary.Features.TablatureDisplay;
using SongLibrary.Features.VideoPlayer;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Features.SongDetail;

public class SongDetailViewModel : ViewModelBase
{
    private static readonly int _lastPracticedUpdateDelaySeconds = 5;

    [Reactive] public string? Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string? LastPracticedText { get; set; }
    [Reactive] public string? Notes { get; set; }
    [Reactive] public bool IsNotesVisible { get; set; }
    [Reactive] public bool HasInitialized { get; set; }

    public TablatureDisplayViewModel TablatureDisplayViewModel { get; }
    public VideoPlayerViewModel VideoPlayerViewModel { get; }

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

        TablatureDisplayViewModel = tablatureDisplayVmFactory();
        TablatureDisplayViewModel.DisposeWith(Disposables);

        VideoPlayerViewModel = videoPlayerVmFactory();
        VideoPlayerViewModel.DisposeWith(Disposables);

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
            if (_currentSong != null)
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

        // Subscribe to all TablatureDisplay events
        TablatureDisplayViewModel.ImageReordered.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                var imageId = _currentSong.ImageIds[args.OldIndex];
                _currentSong.ImageIds.RemoveAt(args.OldIndex);
                _currentSong.ImageIds.Insert(args.NewIndex, imageId);
                await _songDataService.SaveSongAsync(_currentSong);
            }
        }).DisposeWith(Disposables);

        TablatureDisplayViewModel.ImageDeleted.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                _currentSong.ImageIds.RemoveAt(args.Index);
                await _songDataService.SaveSongAsync(_currentSong);
                _imageStorageService.DeleteImage(args.ImageId, "png");
            }
        }).DisposeWith(Disposables);

        TablatureDisplayViewModel.ImageAddRequested.Subscribe(async args =>
        {
            if (_currentSong == null)
                return;

            try
            {
                // Create new image in storage
                var newImageId = Guid.NewGuid();
                await _imageStorageService.SaveImageAsync(args.ImageData, newImageId, "png");

                // Add to song
                _currentSong.ImageIds.Add(newImageId);
                await _songDataService.SaveSongAsync(_currentSong);

                // Add to viewer
                using var stream = new MemoryStream(args.ImageData);
                var bitmap = new Bitmap(stream);
                TablatureDisplayViewModel.AddImage(newImageId, bitmap);

                notificationService.ShowSuccess("Image added successfully");
            }
            catch (Exception ex)
            {
                loggingService.Error("Failed to add new image", ex);
                notificationService.ShowError("Failed to add image. Please try again.");
            }
        }).DisposeWith(Disposables);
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

        VideoPlayerViewModel.Song = song;

        // Load any tablature images in the background
        Observable.Start(() =>
                song.ImageIds.Select(id => (id, _imageStorageService.LoadImage(id, "png"))),
                RxApp.TaskpoolScheduler)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(TablatureDisplayViewModel.LoadImages)
            .DisposeWith(Disposables);

        Observable.Timer(TimeSpan.FromSeconds(_lastPracticedUpdateDelaySeconds), RxApp.TaskpoolScheduler)
                .Subscribe(async _ => await UpdateSongLastPracticed(song))
                .DisposeWith(Disposables); // This timer gets cancelled when the user navigates back (and this VM is disposed)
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _navigateBackSubject.Dispose();
        }
        base.Dispose(disposing);
    }
}