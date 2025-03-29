using SongLibrary.ViewModels;

namespace SongLibrary.Utils;

public class JavascriptBridge(YoutubePlayerController viewModel)
{
    public void notifyState(int state)
    {
        viewModel?.HandleStateChange(state);
    }

    public void notifyTime(double time, double duration)
    {
        Console.WriteLine($"notifyTime called with time: {time}, duration: {duration}");

        viewModel.CurrentTime = time;
        viewModel.Duration = duration;
    }

    public void notifyError(string error)
    {
        Console.WriteLine($"notifyError called with: {error}");
    }
}