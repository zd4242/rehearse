using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse;

/// <summary>
/// Pays the one-time costs of opening the first song while the app sits idle on the song list, so
/// the song detail page opens nearly as quickly the first time as it does afterwards. Without this,
/// the first open initializes Chromium and JIT compiles a few thousand methods on the UI thread.
/// </summary>
internal static class StartupWarmup
{
    private const string _cefLibraryFileName = "libcef.dll";

    private const BindingFlags _declaredMethods =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static void Start(IServiceProvider services)
    {
        var loggingService = services.GetRequiredService<ILoggingService>();

        _ = InitializeWebViewRuntimeAsync(loggingService);
        _ = Task.Run(() => PrecompileCode(services, loggingService));
    }

    /// <summary>
    /// CEF has to initialize on the UI thread, which it does inside the first WebView's constructor. A
    /// WebView that's never attached to a window creates no browser, so one can be created and thrown
    /// away. Most of the cost is loading CEF's ~200MB native library, which can take seconds on a cold
    /// start, so it's loaded in the background first and CEF finds it already loaded. It's read before
    /// being loaded so the disk and antivirus work happens without holding the OS loader lock, which
    /// would stall any DLL the UI thread loads in the meantime.
    /// </summary>
    private static async Task InitializeWebViewRuntimeAsync(ILoggingService loggingService)
    {
        try
        {
            var libraryPath = Path.Combine(AppContext.BaseDirectory, _cefLibraryFileName);
            await Task.Run(() =>
            {
                using (var file = new FileStream(libraryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                           bufferSize: 1, FileOptions.SequentialScan))
                {
                    file.CopyTo(Stream.Null, bufferSize: 1 << 20);
                }

                NativeLibrary.TryLoad(libraryPath, out _);
            });

            await Dispatcher.UIThread.InvokeAsync(() => new WebView().Dispose(), DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex)
        {
            // The YouTube player reports the failure in context if it recurs when a video opens.
            loggingService.Error("Failed to initialize the web view runtime", ex);
        }
    }

    private static void PrecompileCode(IServiceProvider services, ILoggingService loggingService)
    {
        try
        {
            PrewarmTabViewModels(services);
            PrecompileAppCode();
        }
        catch (Exception ex)
        {
            loggingService.Error("Failed to precompile the app's code", ex);
        }
    }

    // Constructing one of each also compiles the framework generics their constructors instantiate
    // (WhenAnyValue, ToPropertyEx, ReactiveCommand...), which precompiling the app's own code can't reach.
    private static void PrewarmTabViewModels(IServiceProvider services)
    {
        services.GetRequiredService<YouTubeVideoPlayerViewModel>().Dispose();
        services.GetRequiredService<LocalVideoPlayerViewModel>().Dispose();
        services.GetRequiredService<TablatureDisplayViewModel>().Dispose();
    }

    // Covers the compiled XAML behind each view too, which is emitted as methods on the view types.
    private static void PrecompileAppCode()
    {
        foreach (var type in typeof(StartupWarmup).Assembly.GetTypes())
        {
            if (type.ContainsGenericParameters)
                continue;

            var methods = type.GetMethods(_declaredMethods).Cast<MethodBase>()
                .Concat(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

            foreach (var method in methods)
            {
                if (method.ContainsGenericParameters || method.GetMethodBody() == null)
                    continue;

                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }
    }
}
