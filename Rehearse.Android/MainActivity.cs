using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using Avalonia.ReactiveUI;
using Rehearse.Mobile.Services;
using Rehearse.Services;

namespace Rehearse.Mobile;

[Activity(
    Label = "Rehearse",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/ic_launcher",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity<MobileApp>, IMobilePlatformServices
{
    public string DeviceName =>
        string.IsNullOrWhiteSpace(Build.Model)
            ? "Android Device"
            : Build.Model!;

    public event Func<bool>? HardwareBackRequested;

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        MobileApp.PlatformServices = this;
        var rootDir = System.IO.Path.Combine(FilesDir!.AbsolutePath, AppDataPaths.AppDataFolderName);
        MobileApp.MobileDataPaths = new AppDataPaths(rootDir);

        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UseReactiveUI();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        BackRequested += (_, e) =>
        {
            if (HandleHardwareBack())
                e.Handled = true;
        };
    }

    public void SetKeepScreenOn(bool keepOn)
    {
        RunOnUiThread(() =>
        {
            if (Window is null)
                return;

            if (keepOn)
                Window.AddFlags(WindowManagerFlags.KeepScreenOn);
            else
                Window.ClearFlags(WindowManagerFlags.KeepScreenOn);
        });
    }

    public void SetImmersiveMode(bool enabled)
    {
        RunOnUiThread(() =>
        {
            if (Window is null)
                return;

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var controller = Window.InsetsController;
                if (controller is null)
                    return;

                if (enabled)
                {
                    controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                    controller.Hide(WindowInsets.Type.SystemBars());
                }
                else
                {
                    controller.Show(WindowInsets.Type.SystemBars());
                }
            }
        });
    }

    public bool OpenExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        try
        {
            var uri = Android.Net.Uri.Parse(url);
            if (uri is null)
                return false;

            var intent = new Intent(Intent.ActionView, uri);
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool HandleHardwareBack()
    {
        var handlers = HardwareBackRequested;
        if (handlers is null)
            return false;

        foreach (var handler in handlers.GetInvocationList().Cast<Func<bool>>())
        {
            if (handler())
                return true;
        }

        return false;
    }
}
