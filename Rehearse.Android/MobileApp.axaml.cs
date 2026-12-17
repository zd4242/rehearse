using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Rehearse.Mobile.Features;
using Rehearse.Mobile.Services;
using Rehearse.Services;
using Rehearse.Services.Contracts;
using Rehearse.Sync;

namespace Rehearse.Mobile;

public partial class MobileApp : Application
{
    public static IMobilePlatformServices? PlatformServices { get; set; }
    public static AppDataPaths? MobileDataPaths { get; set; }

    private IServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ConfigureServices();
    }

    private void ConfigureServices()
    {
        var services = new ServiceCollection();
        var dataPaths = MobileDataPaths ?? AppDataPaths.Default;

        services.AddSingleton(dataPaths);
        services.AddSingleton<ILoggingService>(sp => new FileLoggingService(sp.GetRequiredService<AppDataPaths>()));
        services.AddSingleton<IImageStorageService>(sp => new FileImageStorageService(
            sp.GetRequiredService<ILoggingService>(),
            sp.GetRequiredService<AppDataPaths>()));
        services.AddSingleton<MobileStateStore>();
        services.AddSingleton<MobileLibraryRepository>();
        services.AddSingleton<LibrarySyncService>();
        services.AddSingleton<IMobilePlatformServices>(_ => PlatformServices ?? new FallbackPlatformServices());
        services.AddSingleton<MobileMainViewModel>();

        _serviceProvider = services.BuildServiceProvider();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            var mainVm = _serviceProvider!.GetRequiredService<MobileMainViewModel>();
            singleView.MainView = new MobileMainView
            {
                DataContext = mainVm
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private sealed class FallbackPlatformServices : IMobilePlatformServices
    {
        public string DeviceName => "Android Device";
        public Thickness SafeAreaInsets => default;
        public event Func<bool>? HardwareBackRequested
        {
            add { }
            remove { }
        }
        public event Action<Thickness>? SafeAreaInsetsChanged
        {
            add { }
            remove { }
        }

        public void SetKeepScreenOn(bool keepOn) { }
        public void SetImmersiveMode(bool enabled) { }
        public bool OpenExternalUrl(string url) => false;
    }
}
