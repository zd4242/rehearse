using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class FilePickerService : IFilePickerService
{
    public async Task<string?> OpenFolderPickerAsync(string title)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var topLevel = TopLevel.GetTopLevel(desktop.MainWindow);
        if (topLevel == null)
            return null;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<IStorageFile?> OpenVideoFilePickerAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var topLevel = TopLevel.GetTopLevel(desktop.MainWindow);
        if (topLevel == null)
            return null;

        var videoTypes = new FilePickerFileType("Video Files")
        {
            Patterns = ["*.mp4", "*.mkv", "*.avi", "*.mov", "*.webm"],
            AppleUniformTypeIdentifiers = ["public.movie"],
            MimeTypes = ["video/*"]
        };

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Video",
            AllowMultiple = false,
            FileTypeFilter = [videoTypes] // Apply the video filter here
        });

        return files.FirstOrDefault();
    }
}