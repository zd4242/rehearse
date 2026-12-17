using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Rehearse.Mobile.Services;
using Rehearse.Services;

namespace Rehearse.Mobile;

[Activity(
    Label = "Rehearse",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/ic_launcher",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity<MobileApp>, IMobilePlatformServices, Android.Views.View.IOnApplyWindowInsetsListener
{
    private Thickness _safeAreaInsets;

    public string DeviceName =>
        string.IsNullOrWhiteSpace(Build.Model)
            ? "Android Device"
            : Build.Model!;

    public Thickness SafeAreaInsets => _safeAreaInsets;

    public event Func<bool>? HardwareBackRequested;
    public event Action<Thickness>? SafeAreaInsetsChanged;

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

        if (Window?.Attributes != null && OperatingSystem.IsAndroidVersionAtLeast(30))
            Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.Always;

        Window?.DecorView.SetOnApplyWindowInsetsListener(this);
        Window?.DecorView.RequestApplyInsets();

        BackRequested += (_, e) =>
        {
            if (HandleHardwareBack())
                e.Handled = true;
        };
    }

    public WindowInsets OnApplyWindowInsets(Android.Views.View v, WindowInsets insets)
    {
        var density = Resources?.DisplayMetrics?.Density ?? 1f;
        if (density <= 0)
            density = 1f;

        Thickness dipInsets;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var combined = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            dipInsets = new Thickness(
                combined.Left / density,
                combined.Top / density,
                combined.Right / density,
                combined.Bottom / density);
        }
        else
        {
#pragma warning disable CA1422
            dipInsets = new Thickness(
                insets.SystemWindowInsetLeft / density,
                insets.SystemWindowInsetTop / density,
                insets.SystemWindowInsetRight / density,
                insets.SystemWindowInsetBottom / density);
#pragma warning restore CA1422
        }

        if (_safeAreaInsets != dipInsets)
        {
            _safeAreaInsets = dipInsets;
            Dispatcher.UIThread.Post(() => SafeAreaInsetsChanged?.Invoke(dipInsets));
        }

        return v.OnApplyWindowInsets(insets) ?? insets;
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
