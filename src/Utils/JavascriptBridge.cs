namespace SongLibrary.Utils;

public class JavascriptBridge(YoutubePlayerController controller)
{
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

    public void log(string logMsg)
    {
        System.Console.WriteLine(logMsg);
    }

    public void notifyPlayerReady() => controller.HandlePlayerReady();
}