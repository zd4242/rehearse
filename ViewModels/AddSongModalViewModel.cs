using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using ReactiveUI;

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

    private string _imagePath = string.Empty;
    private Bitmap? _previewImage;
    public Bitmap? PreviewImage
    {
        get => _previewImage;
        private set => this.RaiseAndSetIfChanged(ref _previewImage, value);
    }

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
    public ICommand PasteImageCommand { get; }

    public AddSongModalViewModel()
    {
        PasteImageCommand = ReactiveCommand.CreateFromTask(HandleImagePasteAsync);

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
                    Console.WriteLine("No Clipboard object found on main window");
                    throw new Exception();
                }

                // TODO: better handling of types / parsing clipboard data
                var imageBytes = await clipboard.GetDataAsync("PNG");
                if (imageBytes == null)
                {
                    Console.WriteLine("Couldn't find clipboard data of type png");
                    throw new Exception();
                }

                if (imageBytes is byte[] byteArray)
                {
                    using var imageStream = new MemoryStream(byteArray);
                    PreviewImage = new Bitmap(imageStream);

                    // DO STUFF HERE?

                }
                else
                {
                    Console.WriteLine("Clipboard data wasn't a byte array");
                    throw new Exception();
                }
            }

            // // Create a temporary unique ID for the song
            // var tempSongId = Guid.NewGuid().ToString();

            // // Convert Bitmap to byte array
            // using var memoryStream = new MemoryStream();
            // image.Save(memoryStream);
            // var imageData = memoryStream.ToArray();

            // // Save the image and get its path
            // _imagePath = await _imageStorageService.SaveImageAsync(imageData, tempSongId);

            // // Update the preview
            // PreviewImage = _imageStorageService.LoadImage(_imagePath);
        }
        catch (Exception ex)
        {
            // In a real application, you'd want to show this error to the user
            Console.WriteLine($"Error handling image paste: {ex.Message}");
        }
    }
}
