using System.Windows.Input;
using ReactiveUI;
using Rehearse.Core;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.HomeTab;

public class HomeTabViewModel : ViewModelBase
{
    public ICommand AddTablatureCommand { get; }
    public ICommand AddYouTubeVideoCommand { get; }
    public ICommand AddLocalMediaCommand { get; }

    private readonly IObserver<MediaBase> _addNewTabObserver;
    private readonly IFilePickerService _filePickerService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly INotificationService _notificationService;

    // [Changed Section]: Update constructor to inject services
    public HomeTabViewModel(
        IObserver<MediaBase> addNewTabObserver,
        IModalService modalService,
        IFilePickerService filePickerService,
        IVideoStorageService videoStorageService,
        INotificationService notificationService)
    {
        _addNewTabObserver = addNewTabObserver;
        _filePickerService = filePickerService;
        _videoStorageService = videoStorageService;
        _notificationService = notificationService;
        AddTablatureCommand = ReactiveCommand.Create(AddTablature);
        AddYouTubeVideoCommand = ReactiveCommand.Create(AddYouTubeVideo);
        AddLocalMediaCommand = ReactiveCommand.CreateFromTask(AddLocalMediaAsync);
    }

    private void AddTablature()
    {
        var newMedia = new TablatureMedia { Title = "New Tablature", ImageIds = [] };
        _addNewTabObserver.OnNext(newMedia);
    }

    private void AddYouTubeVideo()
    {
        var newMedia = new YouTubeVideoMedia() { Title = "New YouTube Video" };
        _addNewTabObserver.OnNext(newMedia);
    }

    private async Task AddLocalMediaAsync()
    {
        try
        {
            // 1. Open File Picker (This opens the OS "Modal")
            var file = await _filePickerService.OpenVideoFilePickerAsync();
            if (file == null)
                return;

            // 2. Prepare Metadata
            var videoId = Guid.NewGuid();
            var sourcePath = file.Path.LocalPath; // Note: Ensure this path format is valid for your OS
            var fileName = file.Name;

            // 3. Import video to app storage
            await _videoStorageService.ImportVideoAsync(sourcePath, videoId);

            // 4. Create Media Object
            var newMedia = new LocalVideoMedia()
            {
                Title = "Local Video",
                VideoTitle = fileName,
                VideoId = videoId
            };

            // 5. Notify Parent to add tab
            _addNewTabObserver.OnNext(newMedia);
            _notificationService.ShowSuccess("Video imported successfully.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to import video: {ex.Message}");
        }
    }
}