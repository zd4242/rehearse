namespace Rehearse.Mobile.Services;

public interface IMobilePlatformServices
{
    string DeviceName { get; }
    Thickness SafeAreaInsets { get; }
    event Func<bool>? HardwareBackRequested;
    event Action<Thickness>? SafeAreaInsetsChanged;

    void SetKeepScreenOn(bool keepOn);
    void SetImmersiveMode(bool enabled);
    bool OpenExternalUrl(string url);
}
