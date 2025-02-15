using Avalonia.Media.Imaging;
using ReactiveUI;
using System.IO;
using System.Reactive;
using System.Reactive.Subjects;
using System.Windows.Input;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class SongDetailViewModel : ViewModelBase
{
    private string _title = string.Empty;
    public string Title
    {
        get => _title;
        private set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    private string _artist = string.Empty;
    public string Artist
    {
        get => _artist;
        private set => this.RaiseAndSetIfChanged(ref _artist, value);
    }

    private string _lastPracticedText = string.Empty;
    public string LastPracticedText
    {
        get => _lastPracticedText;
        private set => this.RaiseAndSetIfChanged(ref _lastPracticedText, value);
    }

    private string _notes = string.Empty;
    public string Notes
    {
        get => _notes;
        set => this.RaiseAndSetIfChanged(ref _notes, value);
    }

    private bool _isNotesVisible;
    public bool IsNotesVisible
    {
        get => _isNotesVisible;
        set => this.RaiseAndSetIfChanged(ref _isNotesVisible, value);
    }

    private bool _hasInitialized;
    public bool HasInitialized
    {
        get => _hasInitialized;
        private set => this.RaiseAndSetIfChanged(ref _hasInitialized, value);
    }

    public TablatureDisplayViewModel TablatureDisplay { get; }
    public VideoPlayerViewModel VideoPlayer { get; }

    public ICommand NavigateBackCommand { get; }
    public ICommand ToggleNotesCommand { get; }
    public ICommand SaveNotesCommand { get; }
    public ICommand EditSongCommand { get; }

    private Subject<Unit> _navigateBackSubject;
    public IObservable<Unit> NavigateBack => _navigateBackSubject;

    private readonly IImageStorageService _imageStorageService;
    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IModalService _modalService;
    private Song? _currentSong;

    public SongDetailViewModel(
        IImageStorageService imageStorageService,
        ISongDataService songDataService,
        INotificationService notificationService,
        ILoggingService loggingService,
        IModalService modalService)
    {
        _imageStorageService = imageStorageService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _loggingService = loggingService;
        _modalService = modalService;

        TablatureDisplay = new TablatureDisplayViewModel(notificationService, loggingService);
        VideoPlayer = new VideoPlayerViewModel(new WebView());

        _navigateBackSubject = new Subject<Unit>();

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
            _modalService.ShowModal(CreateEditSongViewModel(_currentSong));
        });

        // Subscribe to all TablatureDisplay events
        Disposables.Add(TablatureDisplay.ImageReordered.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                var imageId = _currentSong.ImageIds[args.OldIndex];
                _currentSong.ImageIds.RemoveAt(args.OldIndex);
                _currentSong.ImageIds.Insert(args.NewIndex, imageId);
                await _songDataService.SaveSongAsync(_currentSong);
            }
        }));

        Disposables.Add(TablatureDisplay.ImageDeleted.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
                _currentSong.ImageIds.RemoveAt(args.Index);
                await _songDataService.SaveSongAsync(_currentSong);
                _imageStorageService.DeleteImage(args.ImageId, "png");
            }
        }));

        Disposables.Add(TablatureDisplay.ImageAddRequested.Subscribe(async args =>
        {
            if (_currentSong != null)
            {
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
                    TablatureDisplay.AddImage(newImageId, bitmap);

                    notificationService.ShowSuccess("Image added successfully");
                }
                catch (Exception ex)
                {
                    loggingService.Error("Failed to add new image", ex);
                    notificationService.ShowError("Failed to add image. Please try again.");
                }
            }
        }));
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

        var images = song.ImageIds
            .Select(id => (id, _imageStorageService.LoadImage(id, "png")));

        TablatureDisplay.LoadImages(images);

        if (!string.IsNullOrEmpty(song.YouTubeUrl))
        {
            VideoPlayer?.LoadVideo(song.YouTubeUrl);
        }
    }

    private EditSongModalViewModel CreateEditSongViewModel(Song? song)
    {
        if (song == null)
        {
            throw new InvalidOperationException();
        }

        var editSongVM = new EditSongModalViewModel(song, false);
        editSongVM.CancelCommand = ReactiveCommand.Create(_modalService.CloseModal);
        editSongVM.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                editSongVM.ApplyChanges();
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

        return editSongVM;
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