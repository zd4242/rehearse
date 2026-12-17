namespace Rehearse.Mobile.Services;

public interface IMobilePlatformServices
{
    string DeviceName { get; }
    event Func<bool>? HardwareBackRequested;

    void SetKeepScreenOn(bool keepOn);
    bool OpenExternalUrl(string url);
}
