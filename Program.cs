using Avalonia.ReactiveUI;
using Rehearse.Core;
using Rehearse.Services;
using Velopack;

namespace Rehearse;

sealed class Program
{
    /// <summary>This copy's claim on the data folder; the app listens on it for a second start (null off Windows).</summary>
    internal static SingleInstance? Primary { get; private set; }

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Handles the installer's and updater's own launches, and must come first.
        VelopackApp.Build().Run();

        // One copy per data folder: a second start raises the first one's window and leaves.
        if (OperatingSystem.IsWindows())
        {
            var name = SingleInstance.NameFor(AppDataPaths.Default.RootDirectory);
            Primary = SingleInstance.TryBecomePrimary(name);
            if (Primary is null)
            {
                SingleInstance.SignalPrimary(name);
                return;
            }
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

        // Let go before the updater waits for this process to exit and starts the new version.
        Primary?.Dispose();
        // A version downloaded meanwhile goes in now, once this one has shut down and saved everything.
        AppUpdateService.ApplyPendingOnExit();
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // .WithInterFont()
            .LogToTrace()
            .UseReactiveUI();

        if (OperatingSystem.IsWindows())
        {
            // Explicit AngleEgl so libmpv's OpenGL render context shares Avalonia's ANGLE/EGL pipeline.
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software]
            });
        }

        return builder;
    }
}
