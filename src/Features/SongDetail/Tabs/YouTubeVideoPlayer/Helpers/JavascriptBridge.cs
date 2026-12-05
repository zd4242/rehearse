using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;

public class JavascriptBridge(YoutubePlayerController controller, ILoggingService loggingService)
{
    // Keep method names here camelCase. PascalCase breaks things for some reason. 
    // Also don't make the methods static

    public void notifyState(int state)
    {
        controller.HandleStateChange(state);
    }

    public void notifyTime(double time, double duration)
    {
        controller.CurrentTime = time;
        controller.Duration = duration;
    }

    public void notifyPlaybackRate(double rate)
    {
        controller.PlaybackRate = rate;
    }

    public void notifyVolume(double volume)
    {
        controller.Volume = volume;
    }

    public void notifyError(string error)
    {
        loggingService.Error($"{nameof(JavascriptBridge)} - notifyError called with: {error}");
    }

    public void notifyHostReady() => controller.HandleHostReady();

    public void notifyPlayerReady() => controller.HandlePlayerReady();

    public void log(string msg, LogLevel logLevel)
    {
        loggingService.Log(logLevel, msg);
    }
}