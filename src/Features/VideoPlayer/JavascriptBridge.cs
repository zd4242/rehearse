namespace SongLibrary.Features.VideoPlayer;

public class JavascriptBridge(YoutubePlayerController controller)
{
    public void NotifyState(int state)
    {
        controller?.HandleStateChange(state);
    }

    public void NotifyTime(double time, double duration)
    {
        controller.CurrentTime = time;
        controller.Duration = duration;
    }

    public void NotifyPlaybackRate(double rate)
    {
        controller.PlaybackRate = rate;
    }

    public static void NotifyError(string error)
    {
        Console.WriteLine($"notifyError called with: {error}");
    }

    public static void Log(string logMsg)
    {
        Console.WriteLine(logMsg);
    }

    public void NotifyPlayerReady() => controller.HandlePlayerReady();
}