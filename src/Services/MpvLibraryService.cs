using System.IO;
using System.Runtime.InteropServices;
using Rehearse.Platform.Mpv;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

/// <summary>
/// Preloads libmpv-2.dll in the background at app startup so the first local video opens
/// without paying cold disk/antivirus load latency on the UI thread.
/// </summary>
public sealed class MpvLibraryService : IMpvLibraryService
{
    private readonly Task _loadTask;

    public MpvLibraryService()
    {
        _loadTask = Task.Run(LoadLibrary);
    }

    public Task EnsureLoadedAsync() => _loadTask;

    private static void LoadLibrary()
    {
        var libraryPath = Path.Combine(AppContext.BaseDirectory, MpvNative.LibraryName);
        if (!File.Exists(libraryPath))
            throw new FileNotFoundException(
                $"Could not find {MpvNative.LibraryName} at '{libraryPath}'. Run scripts/fetch-libmpv.ps1 to download it.",
                libraryPath);

        // Sequentially read before LoadLibrary so disk and antivirus scanning happen outside the OS loader lock.
        using (var file = new FileStream(libraryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                   bufferSize: 1, FileOptions.SequentialScan))
        {
            file.CopyTo(Stream.Null, bufferSize: 1 << 20);
        }

        if (!NativeLibrary.TryLoad(libraryPath, out _))
            throw new DllNotFoundException($"Failed to load {MpvNative.LibraryName} from '{libraryPath}'.");
    }
}
