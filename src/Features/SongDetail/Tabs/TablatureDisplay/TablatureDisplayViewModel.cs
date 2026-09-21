using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public class TablatureDisplayViewModel : ViewModelBase
{
    public ObservableCollection<TablatureImage> Images { get; } = [];

    [Reactive] public int SelectedIndex { get; set; }
    [Reactive] public bool IsManagingImages { get; set; }

    [ObservableAsProperty] public bool HasImages { get; }
    [ObservableAsProperty] public int TotalImageCount { get; }
    [ObservableAsProperty] public int CurrentPageNumber { get; }
    [ObservableAsProperty] public bool CanGoToNext { get; }
    [ObservableAsProperty] public bool CanGoToPrevious { get; }

    // Commands
    public ICommand HandleImagePasteCommand { get; }
    public ICommand NextImageCommand { get; }
    public ICommand PreviousImageCommand { get; }
    public ICommand ToggleImageManagementCommand { get; }
    public ICommand MoveImageUpCommand { get; }
    public ICommand MoveImageDownCommand { get; }
    public ICommand DeleteCurrentImageCommand { get; }
    public ICommand RevealCurrentImageCommand { get; }
    public ICommand CopyCurrentImageCommand { get; }
    public ICommand OpenCurrentImageInEditorCommand { get; }

    // Services
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IImageStorageService _imageStorageService;

    public record ImageReorderEventArgs(int OldIndex, int NewIndex);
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
        IHotkeyService hotkeyService,
        IImageStorageService imageStorageService)
    {
        _notificationService = notificationService;
        _loggingService = loggingService;
        _imageStorageService = imageStorageService;

        _imageReordered = new Subject<ImageReorderEventArgs>();
        _imageDeleted = new Subject<ImageDeleteEventArgs>();
        _imageAddRequested = new Subject<ImageAddRequestEventArgs>();

        var imageCount = Observable
            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => Images.CollectionChanged += h,
                h => Images.CollectionChanged -= h)
            .Select(_ => Images.Count)
            .StartWith(Images.Count);

        imageCount
            .Select(count => count > 0)
            .ToPropertyEx(this, x => x.HasImages);

        imageCount.ToPropertyEx(this, x => x.TotalImageCount);

        this.WhenAnyValue(x => x.SelectedIndex)
            .CombineLatest(imageCount, (index, count) => count > 0 ? index + 1 : 0)
            .ToPropertyEx(this, x => x.CurrentPageNumber);

        this.WhenAnyValue(x => x.SelectedIndex)
            .CombineLatest(imageCount, (index, count) => index < count - 1)
            .ToPropertyEx(this, x => x.CanGoToNext);

        this.WhenAnyValue(x => x.SelectedIndex)
            .Select(index => index > 0)
            .ToPropertyEx(this, x => x.CanGoToPrevious);

        NextImageCommand = ReactiveCommand.Create(
            () => ChangeImage(1),
            this.WhenAnyValue(x => x.CanGoToNext));

        PreviousImageCommand = ReactiveCommand.Create(
            () => ChangeImage(-1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        ToggleImageManagementCommand = ReactiveCommand.Create(() => { IsManagingImages = !IsManagingImages; });

        HandleImagePasteCommand = ReactiveCommand.CreateFromTask(AddImageFromClipboard);

        MoveImageUpCommand = ReactiveCommand.Create(
            () => MoveImage(SelectedIndex, SelectedIndex - 1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        MoveImageDownCommand = ReactiveCommand.Create(
            () => MoveImage(SelectedIndex, SelectedIndex + 1),
            this.WhenAnyValue(x => x.CanGoToNext));

        DeleteCurrentImageCommand = ReactiveCommand.CreateFromTask(DeleteCurrentImage);

        var hasImages = this.WhenAnyValue(x => x.HasImages);

        RevealCurrentImageCommand = ReactiveCommand.Create(RevealCurrentImage, hasImages);
        CopyCurrentImageCommand = ReactiveCommand.Create(CopyCurrentImageToClipboard, hasImages);
        OpenCurrentImageInEditorCommand = ReactiveCommand.Create(OpenCurrentImageInEditor, hasImages);

        SetUpHotkeys(hotkeyService);
    }

    public void LoadImages(IEnumerable<(Guid Id, Bitmap? Image)> images)
    {
        // Clear before disposing so the carousel stops drawing the old bitmaps first.
        var previous = Images.ToList();
        Images.Clear();

        foreach (var stale in previous)
        {
            stale.Image.Dispose();
        }

        foreach (var (id, image) in images)
        {
            if (image != null)
            {
                Images.Add(new TablatureImage(id, image));
            }
        }

        SelectedIndex = 0;
    }

    public void AddImage(Guid id, Bitmap image)
    {
        Images.Add(new TablatureImage(id, image));
        SelectedIndex = Images.Count - 1;
    }

    public void ChangeImage(int direction)
    {
        var newIndex = SelectedIndex + direction;
        if (newIndex < 0 || newIndex >= Images.Count)
            return;

        SelectedIndex = newIndex;
    }

    public void MoveImage(int oldIndex, int newIndex)
    {
        if (oldIndex == newIndex)
            return;

        if (oldIndex < 0 || oldIndex >= Images.Count || newIndex < 0 || newIndex >= Images.Count)
            return;

        Images.Move(oldIndex, newIndex);
        SelectedIndex = newIndex;

        _imageReordered.OnNext(new ImageReorderEventArgs(oldIndex, newIndex));
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // up or left arrow -> previous page
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Up), new KeyGesture(Key.Left)],
                PreviousImageCommand,
                scope: this
            ).DisposeWith(d);

            // down or right arrow -> next page
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Down), new KeyGesture(Key.Right)],
                NextImageCommand,
                scope: this
            ).DisposeWith(d);

            // ctrl + V -> paste image
            hotkeyService.RegisterKey(
                new KeyGesture(Key.V, KeyModifiers.Control),
                HandleImagePasteCommand,
                scope: this
            ).DisposeWith(d);
        });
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
        if (Images.Count == 0)
            return;

        var result = await ShowDeleteConfirmationDialog();
        if (!result)
            return;

        var deletedIndex = SelectedIndex;
        var deletedImage = Images[deletedIndex];

        // Remove before disposing so the carousel drops the bitmap from its snapshot first.
        Images.RemoveAt(deletedIndex);
        deletedImage.Image.Dispose();

        SelectedIndex = Math.Clamp(SelectedIndex, 0, Math.Max(0, Images.Count - 1));

        // The index is the slot the page occupied, which is what the persistence layer removes.
        _imageDeleted.OnNext(new ImageDeleteEventArgs(deletedImage.Id, deletedIndex));

        if (Images.Count == 0)
            IsManagingImages = false;
    }

    private static Task<bool> ShowDeleteConfirmationDialog()
    {
        // You'll need to implement this using your preferred dialog approach
        // For now, returning true to simulate user confirmation
        return Task.FromResult(true);
    }

    private void RevealCurrentImage()
    {
        if (!TryGetCurrentImagePath(out var imagePath))
            return;

        try
        {
            ShellIntegration.RevealInFileBrowser(imagePath);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to reveal image at {imagePath}", ex);
            _notificationService.ShowError("Could not open the file location.");
        }
    }

    private void OpenCurrentImageInEditor()
    {
        if (!TryGetCurrentImagePath(out var imagePath))
            return;

        try
        {
            ShellIntegration.OpenWithDefaultApplication(imagePath);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to open image at {imagePath}", ex);
            _notificationService.ShowError("Could not open the image. No application is associated with this file type.");
        }
    }

    /// <summary>
    /// Copies from the decoded bitmap rather than the stored file, so the page on screen is
    /// always what lands on the clipboard even if its file has since gone missing.
    /// </summary>
    private void CopyCurrentImageToClipboard()
    {
        var current = CurrentImage;
        if (current == null)
            return;

        try
        {
            if (!ClipboardImage.TrySetImage(current.Image))
            {
                _loggingService.Warning($"Clipboard refused the image for ID {current.Id}");
                _notificationService.ShowWarning("Could not copy the image. Another application is using the clipboard.");
                return;
            }

            _notificationService.ShowSuccess("Image copied to clipboard");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to copy image with ID {current.Id} to the clipboard", ex);
            _notificationService.ShowError("Failed to copy the image. Please try again.");
        }
    }

    private TablatureImage? CurrentImage => Images.ElementAtOrDefault(SelectedIndex);

    private bool TryGetCurrentImagePath([NotNullWhen(true)] out string? imagePath)
    {
        imagePath = null;

        var current = CurrentImage;
        if (current == null)
            return false;

        if (!_imageStorageService.ImageExists(current.Id))
        {
            _loggingService.Warning($"Tablature image file is missing for ID {current.Id}");
            _notificationService.ShowWarning("This image is no longer on disk.");
            return false;
        }

        imagePath = _imageStorageService.GetImagePath(current.Id);
        return true;
    }

    private void DisposeImages()
    {
        foreach (var image in Images)
        {
            image.Image.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeImages();
            _imageReordered.Dispose();
            _imageDeleted.Dispose();
            _imageAddRequested.Dispose();
        }

        base.Dispose(disposing);
    }
}
