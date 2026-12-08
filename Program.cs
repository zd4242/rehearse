using Avalonia.ReactiveUI;

namespace Rehearse;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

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
