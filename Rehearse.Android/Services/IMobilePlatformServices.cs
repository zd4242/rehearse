namespace Rehearse.Mobile.Services;

public interface IMobilePlatformServices
{
    string DeviceName { get; }
    event Func<bool>? HardwareBackRequested;

    void SetKeepScreenOn(bool keepOn);
    void SetImmersiveMode(bool enabled);
    bool OpenExternalUrl(string url);
}
