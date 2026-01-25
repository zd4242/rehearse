using Avalonia.Platform.Storage;

namespace Rehearse.Services.Contracts;

public interface IFilePickerService
{
    Task<IStorageFile?> OpenVideoFilePickerAsync();
}