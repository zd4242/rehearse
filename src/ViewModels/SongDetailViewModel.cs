using Avalonia.Media.Imaging;
using ReactiveUI;
using System.IO;
using System.Reactive;
using System.Reactive.Subjects;
using System.Windows.Input;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using ReactiveUI.Fody.Helpers;
using LibVLCSharp.Shared;

namespace SongLibrary.ViewModels;

public class SongDetailViewModel : ViewModelBase
{
    [Reactive] public string? Title { get; set; }
    [Reactive] public string? Artist { get; set; }
    [Reactive] public string? LastPracticedText { get; set; }
    [Reactive] public string? Notes { get; set; }
    [Reactive] public bool IsNotesVisible { get; set; }
    [Reactive] public bool HasInitialized { get; set; }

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
        VideoPlayer = new VideoPlayerViewModel(loggingService);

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

    private async Task InitializeVLCAsync()
    {
        try
        {
            await Task.Run(() =>
            {
                Core.Initialize();
                Console.WriteLine("LibVLCSharp initialized in the background.");
            });

            Console.WriteLine("LibVLCSharp initialization complete.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error initializing LibVLCSharp: {ex}");
        }
    }

    public async Task LoadSong(Song song)
    {
        await InitializeVLCAsync();
        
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

        // VideoPlayer.LoadVideo("https://www3.cde.ca.gov/download/rod/big_buck_bunny.mp4");
        // await VideoPlayer.LoadVideo("https://www.youtube.com/watch?v=CGK9hp1srx4");

        if (!string.IsNullOrEmpty(song.YouTubeUrl))
        {
            await VideoPlayer.LoadVideo(song.YouTubeUrl);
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