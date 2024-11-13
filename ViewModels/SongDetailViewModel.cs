using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Reactive;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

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

    private ObservableCollection<Bitmap> _images;
    public ObservableCollection<Bitmap> Images
    {
        get => _images;
        private set => this.RaiseAndSetIfChanged(ref _images, value);
    }

    private bool _hasInitialized;
    public bool HasInitialized
    {
        get => _hasInitialized;
        private set => this.RaiseAndSetIfChanged(ref _hasInitialized, value);
    }

    private bool _isManagingImages;
    public bool IsManagingImages
    {
        get => _isManagingImages;
        set => this.RaiseAndSetIfChanged(ref _isManagingImages, value);
    }

    private int _currentImageIndex;
    public int CurrentImageIndex
    {
        get => _currentImageIndex + 1; // Add 1 for display purposes (1-based indexing)
        private set => this.RaiseAndSetIfChanged(ref _currentImageIndex, value);
    }

    public int TotalImageCount => Images.Count;

    private Bitmap? _currentImage;
    public Bitmap? CurrentImage
    {
        get => _currentImage;
        private set => this.RaiseAndSetIfChanged(ref _currentImage, value);
    }

    public bool CanGoToNext => _currentImageIndex < Images.Count - 1;
    public bool CanGoToPrevious => _currentImageIndex > 0;

    public ICommand NavigateBackCommand { get; }
    public ICommand ToggleNotesCommand { get; }
    public ICommand SaveNotesCommand { get; }
    public ICommand HandleImagePasteCommand { get; }
    public ICommand NextImageCommand { get; }
    public ICommand PreviousImageCommand { get; }
    public ICommand ToggleImageManagementCommand { get; }
    public ICommand MoveImageLeftCommand { get; }
    public ICommand MoveImageRightCommand { get; }
    public ICommand DeleteCurrentImageCommand { get; }

    private Subject<Unit> _navigateBackSubject;
    public IObservable<Unit> NavigateBack => _navigateBackSubject;

    private readonly IImageStorageService _imageStorageService;
    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private Song? _currentSong;

    public SongDetailViewModel(IImageStorageService imageStorageService, ISongDataService songDataService,
        INotificationService notificationService, ILoggingService loggingService)
    {
        _imageStorageService = imageStorageService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _loggingService = loggingService;

        _images = new ObservableCollection<Bitmap>();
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

        NextImageCommand = ReactiveCommand.Create(
            () => NavigateImage(1),
            this.WhenAnyValue(x => x.CanGoToNext));

        PreviousImageCommand = ReactiveCommand.Create(
            () => NavigateImage(-1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        HandleImagePasteCommand = ReactiveCommand.CreateFromTask(AddImageFromClipboard);

        ToggleImageManagementCommand = ReactiveCommand.Create(() =>
       {
           IsManagingImages = !IsManagingImages;
       });

        MoveImageLeftCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_currentImageIndex > 0 && _currentSong != null)
            {
                // Swap image IDs in the song
                var imageIds = _currentSong.ImageIds;
                var temp = imageIds[_currentImageIndex];
                imageIds[_currentImageIndex] = imageIds[_currentImageIndex - 1];
                imageIds[_currentImageIndex - 1] = temp;

                // Swap images in the view model
                var tempBitmap = Images[_currentImageIndex];
                Images[_currentImageIndex] = Images[_currentImageIndex - 1];
                Images[_currentImageIndex - 1] = tempBitmap;

                // Update current index and save changes
                _currentImageIndex--;
                UpdateCurrentImage();
                await _songDataService.SaveSongAsync(_currentSong);

                this.RaisePropertyChanged(nameof(CurrentImageIndex));
                this.RaisePropertyChanged(nameof(CanGoToNext));
                this.RaisePropertyChanged(nameof(CanGoToPrevious));

                _notificationService.ShowSuccess("Image order updated");
            }
        });

        MoveImageRightCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_currentImageIndex < Images.Count - 1 && _currentSong != null)
            {
                // Swap image IDs in the song
                var imageIds = _currentSong.ImageIds;
                var temp = imageIds[_currentImageIndex];
                imageIds[_currentImageIndex] = imageIds[_currentImageIndex + 1];
                imageIds[_currentImageIndex + 1] = temp;

                // Swap images in the view model
                var tempBitmap = Images[_currentImageIndex];
                Images[_currentImageIndex] = Images[_currentImageIndex + 1];
                Images[_currentImageIndex + 1] = tempBitmap;

                // Update current index and save changes
                _currentImageIndex++;
                UpdateCurrentImage();
                await _songDataService.SaveSongAsync(_currentSong);

                this.RaisePropertyChanged(nameof(CurrentImageIndex));
                this.RaisePropertyChanged(nameof(CanGoToNext));
                this.RaisePropertyChanged(nameof(CanGoToPrevious));

                _notificationService.ShowSuccess("Image order updated");
            }
        });

        DeleteCurrentImageCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_currentSong != null && Images.Count > 0)
            {
                // Show confirmation dialog
                var result = await ShowDeleteConfirmationDialog();
                if (!result) return;

                // Get the image ID to delete
                var imageId = _currentSong.ImageIds[_currentImageIndex];

                // Remove from song
                _currentSong.ImageIds.RemoveAt(_currentImageIndex);

                // Remove from view model
                Images.RemoveAt(_currentImageIndex);

                // Update current index if necessary
                if (_currentImageIndex >= Images.Count)
                {
                    _currentImageIndex = Math.Max(0, Images.Count - 1);
                }

                // Update UI
                UpdateCurrentImage();
                await _songDataService.SaveSongAsync(_currentSong);

                this.RaisePropertyChanged(nameof(CurrentImageIndex));
                this.RaisePropertyChanged(nameof(TotalImageCount));
                this.RaisePropertyChanged(nameof(CanGoToNext));
                this.RaisePropertyChanged(nameof(CanGoToPrevious));

                _notificationService.ShowSuccess("Image deleted successfully");

                // Exit management mode if no images left
                if (Images.Count == 0)
                {
                    IsManagingImages = false;
                }
            }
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

        LoadImages(song);
    }

    private void UpdateCurrentImage()
    {
        CurrentImage = _currentImageIndex >= 0 && _currentImageIndex < Images.Count
            ? Images[_currentImageIndex]
            : null;
    }

    private void LoadImages(Song song)
    {
        Images.Clear();
        _currentImageIndex = 0;

        foreach (var imageId in song.ImageIds)
        {
            var bitmap = _imageStorageService.LoadImage(imageId, "png");
            if (bitmap != null)
            {
                Images.Add(bitmap);
            }
        }

        UpdateCurrentImage();

        this.RaisePropertyChanged(nameof(TotalImageCount));
        this.RaisePropertyChanged(nameof(CanGoToNext));
        this.RaisePropertyChanged(nameof(CanGoToPrevious));
        this.RaisePropertyChanged(nameof(CurrentImageIndex));
    }

    private void NavigateImage(int direction)
    {
        var newIndex = _currentImageIndex + direction;
        if (newIndex >= 0 && newIndex < Images.Count)
        {
            _currentImageIndex = newIndex;
            UpdateCurrentImage();

            // Notify property changes
            this.RaisePropertyChanged(nameof(CurrentImageIndex));
            this.RaisePropertyChanged(nameof(CanGoToNext));
            this.RaisePropertyChanged(nameof(CanGoToPrevious));
        }
    }

    private async Task<bool> ShowDeleteConfirmationDialog()
    {
        // You'll need to implement this using your preferred dialog approach
        // For now, returning true to simulate user confirmation
        return true;
    }

    private async Task AddImageFromClipboard()
    {
        try
        {
            if (_currentSong == null)
            {
                _loggingService.Warning("No song loaded when attempting to paste image");
                return;
            }

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var clipboard = desktop.MainWindow?.Clipboard;
                if (clipboard == null)
                {
                    _loggingService.Error("No Clipboard object found when attempting to paste image");
                    return;
                }

                var imageBytes = await clipboard.GetDataAsync("PNG");
                if (imageBytes is not byte[] byteArray)
                {
                    _notificationService.ShowWarning("No image found in clipboard. Try copying the image again.");
                    return;
                }

                using var imageStream = new MemoryStream(byteArray);
                var bitmap = new Bitmap(imageStream);

                var newImageId = Guid.NewGuid();
                await _imageStorageService.SaveImageAsync(bitmap, newImageId, "png");

                _currentSong.ImageIds.Add(newImageId);
                Images.Add(bitmap);

                // Navigate to the newly added image
                _currentImageIndex = Images.Count - 1;
                UpdateCurrentImage();

                // Notify property changes
                this.RaisePropertyChanged(nameof(CurrentImageIndex));
                this.RaisePropertyChanged(nameof(TotalImageCount));
                this.RaisePropertyChanged(nameof(CanGoToNext));
                this.RaisePropertyChanged(nameof(CanGoToPrevious));

                await _songDataService.SaveSongAsync(_currentSong);

                _notificationService.ShowSuccess("Image added successfully");
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to handle image paste", ex);
            _notificationService.ShowError("Failed to add image. Please try again.");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var image in Images)
            {
                image.Dispose();
            }
            _navigateBackSubject.Dispose();
        }
        base.Dispose(disposing);
    }
}