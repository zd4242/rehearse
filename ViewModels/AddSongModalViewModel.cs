using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using ReactiveUI;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels;

public class AddSongModalViewModel : ViewModelBase
{
    private string _title = string.Empty;
    public string Title
    {
        get => _title;
        set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    private string _artist = string.Empty;
    public string Artist
    {
        get => _artist;
        set => this.RaiseAndSetIfChanged(ref _artist, value);
    }

    private string _notes = string.Empty;
    public string Notes
    {
        get => _notes;
        set => this.RaiseAndSetIfChanged(ref _notes, value);
    }

    private Bitmap? _previewImage;
    private readonly ILoggingService _loggingService;

    public Bitmap? PreviewImage
    {
        get => _previewImage;
        private set => this.RaiseAndSetIfChanged(ref _previewImage, value);
    }

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
    public ICommand PasteImageCommand { get; }

    public AddSongModalViewModel(ILoggingService loggingService)
    {
        PasteImageCommand = ReactiveCommand.CreateFromTask(HandleImagePasteAsync);
        _loggingService = loggingService;
    }

    private async Task HandleImagePasteAsync()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var clipboard = desktop.MainWindow?.Clipboard;
                if (clipboard == null)
                {
                    _loggingService.Error($"No Clipboard object found on main window in {nameof(HandleImagePasteAsync)}");
                    return;
                }

                // TODO: better handling of types / parsing clipboard data
                var imageBytes = await clipboard.GetDataAsync("PNG");
                if (imageBytes == null)
                {
                    _loggingService.Error($"Couldn't find clipboard data of type png in {nameof(HandleImagePasteAsync)}");
                    return;
                }

                if (imageBytes is byte[] byteArray)
                {
                    using var imageStream = new MemoryStream(byteArray);
                    PreviewImage = new Bitmap(imageStream);
                }
                else
                {
                    _loggingService.Error($"Clipboard data wasn't a byte array in {nameof(HandleImagePasteAsync)}");
                }
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error handling image paste in {nameof(HandleImagePasteAsync)}: {ex.Message}");
        }
    }
}
