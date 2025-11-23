using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public class TablatureDisplayViewModel : ViewModelBase, IActivatableViewModel
{
    private readonly ObservableCollection<(Guid Id, Bitmap Image)> _images;
    public ObservableCollection<Bitmap> Images => new(_images.Select(x => x.Image));

    [Reactive] public bool HasImages { get; set; }

    private bool _isManagingImages;
    public bool IsManagingImages
    {
        get => _isManagingImages;
        set => this.RaiseAndSetIfChanged(ref _isManagingImages, value);
    }

    private int _currentImageIndex;
    public int CurrentImageIndex
    {
        get => _currentImageIndex + 1;
        private set => this.RaiseAndSetIfChanged(ref _currentImageIndex, value);
    }

    public int TotalImageCount => Images.Count;

    private Bitmap? _currentImage;
    public Bitmap? CurrentImage
    {
        get => _currentImage;
        private set
        {
            this.RaiseAndSetIfChanged(ref _currentImage, value);
            HasImages = value != null;
        }
    }
    public bool CanGoToNext => _currentImageIndex < Images.Count - 1;
    public bool CanGoToPrevious => _currentImageIndex > 0;

    // Commands
    public ICommand HandleImagePasteCommand { get; }
    public ICommand NextImageCommand { get; }
    public ICommand PreviousImageCommand { get; }
    public ICommand ToggleImageManagementCommand { get; }
    public ICommand MoveImageLeftCommand { get; }
    public ICommand MoveImageRightCommand { get; }
    public ICommand DeleteCurrentImageCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    // Services
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;

    public record ImageReorderEventArgs(Guid ImageId, int OldIndex, int NewIndex);
    public record ImageDeleteEventArgs(Guid ImageId, int Index);
    public record ImageAddRequestEventArgs(byte[] ImageData);

    private readonly Subject<ImageReorderEventArgs> _imageReordered;
    public IObservable<ImageReorderEventArgs> ImageReordered => _imageReordered;

    private readonly Subject<ImageDeleteEventArgs> _imageDeleted;
    public IObservable<ImageDeleteEventArgs> ImageDeleted => _imageDeleted;

    private readonly Subject<ImageAddRequestEventArgs> _imageAddRequested;
    public IObservable<ImageAddRequestEventArgs> ImageAddRequested => _imageAddRequested;

    public TablatureDisplayViewModel(
        INotificationService notificationService,
        ILoggingService loggingService,
        IHotkeyService hotkeyService)
    {
        _notificationService = notificationService;
        _loggingService = loggingService;

        _images = [];
        _imageReordered = new Subject<ImageReorderEventArgs>();
        _imageDeleted = new Subject<ImageDeleteEventArgs>();
        _imageAddRequested = new Subject<ImageAddRequestEventArgs>();

        NextImageCommand = ReactiveCommand.Create(
            () => NavigateImage(1),
            this.WhenAnyValue(x => x.CanGoToNext));

        PreviousImageCommand = ReactiveCommand.Create(
            () => NavigateImage(-1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        ToggleImageManagementCommand = ReactiveCommand.Create(() => { IsManagingImages = !IsManagingImages; });

        HandleImagePasteCommand = ReactiveCommand.CreateFromTask(AddImageFromClipboard);
        MoveImageLeftCommand = ReactiveCommand.Create(() => AdjustImageOrder(-1));
        MoveImageRightCommand = ReactiveCommand.Create(() => AdjustImageOrder(1));
        DeleteCurrentImageCommand = ReactiveCommand.CreateFromTask(DeleteCurrentImage);

        SetUpHotkeys(hotkeyService);
    }

    public void LoadImages(IEnumerable<(Guid Id, Bitmap? Image)> images)
    {
        foreach (var image in _images)
        {
            image.Image.Dispose();
        }
        _images.Clear();

        foreach (var (id, image) in images)
        {
            if (image != null)
            {
                _images.Add((id, image));
            }
        }

        _currentImageIndex = 0;
        UpdateCurrentImage();
        UpdateNavigationState();
    }

    public void AddImage(Guid id, Bitmap image)
    {
        _images.Add((id, image));
        _currentImageIndex = _images.Count - 1;
        UpdateCurrentImage();
        UpdateNavigationState();
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // left or down arrow -> previous image
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Left), new KeyGesture(Key.Down)],
                PreviousImageCommand
            ).DisposeWith(d);

            // right or up arrow -> next image
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Right), new KeyGesture(Key.Up)],
                NextImageCommand
            ).DisposeWith(d);

            // ctrl + V -> paste image
            hotkeyService.RegisterKey(
                new KeyGesture(Key.V, KeyModifiers.Control),
                HandleImagePasteCommand
            ).DisposeWith(d);
        });
    }

    private void AdjustImageOrder(int direction)
    {
        if ((_currentImageIndex == 0 && direction < 0) ||
            (_currentImageIndex == _images.Count - 1 && direction > 0))
        {
            return;
        }

        var oldIndex = _currentImageIndex;
        var newIndex = _currentImageIndex + direction;

        // Swap images locally
        var temp = _images[oldIndex];
        _images[oldIndex] = _images[newIndex];
        _images[newIndex] = temp;

        // Update current index and UI
        _currentImageIndex = newIndex;
        UpdateCurrentImage();
        UpdateNavigationState();

        // Notify parent of the change
        _imageReordered.OnNext(new(temp.Id, oldIndex, newIndex));
    }

    private async Task AddImageFromClipboard()
    {
        try
        {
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

                _imageAddRequested.OnNext(new ImageAddRequestEventArgs(byteArray));
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to handle image paste", ex);
            _notificationService.ShowError("Failed to add image. Please try again.");
        }
    }

    private async Task DeleteCurrentImage()
    {
        if (_images.Count == 0)
        {
            return;
        }

        var result = await ShowDeleteConfirmationDialog();
        if (!result)
            return;

        var deletedImage = _images[_currentImageIndex];

        // Remove locally
        _images.RemoveAt(_currentImageIndex);

        // Update indices if necessary
        if (_currentImageIndex >= _images.Count)
        {
            _currentImageIndex = Math.Max(0, _images.Count - 1);
        }

        // Update UI
        UpdateCurrentImage();
        UpdateNavigationState();

        // Notify parent
        _imageDeleted.OnNext(new(deletedImage.Id, _currentImageIndex));

        if (_images.Count == 0)
        {
            IsManagingImages = false;
        }
    }

    private void NavigateImage(int direction)
    {
        var newIndex = _currentImageIndex + direction;
        if (newIndex >= 0 && newIndex < Images.Count)
        {
            _currentImageIndex = newIndex;
            UpdateCurrentImage();

            this.RaisePropertyChanged(nameof(CurrentImageIndex));
            this.RaisePropertyChanged(nameof(CanGoToNext));
            this.RaisePropertyChanged(nameof(CanGoToPrevious));
        }
    }

    private void UpdateCurrentImage()
    {
        CurrentImage = _currentImageIndex >= 0 && _currentImageIndex < Images.Count
            ? Images[_currentImageIndex]
            : null;
    }

    private static Task<bool> ShowDeleteConfirmationDialog()
    {
        // You'll need to implement this using your preferred dialog approach
        // For now, returning true to simulate user confirmation
        return Task.FromResult(true);
    }

    private void UpdateNavigationState()
    {
        this.RaisePropertyChanged(nameof(CurrentImageIndex));
        this.RaisePropertyChanged(nameof(TotalImageCount));
        this.RaisePropertyChanged(nameof(CanGoToNext));
        this.RaisePropertyChanged(nameof(CanGoToPrevious));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var image in _images)
            {
                image.Image.Dispose();
            }
            _imageReordered.Dispose();
            _imageDeleted.Dispose();
        }

        base.Dispose(disposing);
    }
}