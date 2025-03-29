using SongLibrary.ViewModels;

namespace SongLibrary.Utils;

public class JavascriptBridge
{
    private TestViewModel _viewModel;

    public JavascriptBridge(TestViewModel viewModel)
    {
        _viewModel = viewModel;
    }

    public void notifyState(int state)
    {
        _viewModel?.HandleStateChange(state);
    }

    public void notifyTime(double time, double duration)
    {
        Console.WriteLine($"notifyTime called with time: {time}, duration: {duration}");
        _viewModel.CurrentTime = time;
        _viewModel.Duration = duration;
    }

    public void notifyError(string error)
    {
        Console.WriteLine($"notifyError called with: {error}");
    }
}