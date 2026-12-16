using Avalonia.Platform.Storage;

namespace Rehearse.Services.Contracts;

public interface IFilePickerService
{
    Task<IStorageFile?> OpenVideoFilePickerAsync();

    /// <summary>Asks for a folder; null when cancelled.</summary>
    Task<string?> OpenFolderPickerAsync(string title);
}