namespace Rehearse.Features.VideoPlayer;

public class JavascriptBridge(YoutubePlayerController controller)
{
    // Keep method names here camelCase. PascalCase breaks things for some reason. 
    // Also don't make the methods static

    public void notifyState(int state)
    {
        controller?.HandleStateChange(state);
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

    public void notifyError(string error)
    {
        Console.WriteLine($"notifyError called with: {error}");
    }

    public void notifyPlayerReady() => controller.HandlePlayerReady();
}