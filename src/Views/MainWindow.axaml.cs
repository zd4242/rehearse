using Avalonia.Input;
using Avalonia.Interactivity;

namespace SongLibrary.Views;

public partial class MainWindow : Window
{
    private PathIcon? _maximizeIcon;

    public MainWindow()
    {
        InitializeComponent();

#if DEBUG
        this.AttachDevTools();
#endif

        _maximizeIcon = this.FindControl<PathIcon>("MaximizeIcon");
        UpdateMaximizeRestoreButton();

        this.GetObservable(WindowStateProperty)
            .Subscribe(x => UpdateMaximizeRestoreButton());
    }

    private void UpdateMaximizeRestoreButton()
    {
        if (_maximizeIcon != null)
        {
            if (WindowState == WindowState.Maximized)
            {
                _maximizeIcon.Data = Avalonia.Media.Geometry.Parse(
                    "M4,8H8V4H20V16H16V20H4V8M16,8V14H18V6H10V8H16M6,12V18H14V12H6Z");
            }
            else
            {
                _maximizeIcon.Data = Avalonia.Media.Geometry.Parse(
                    "M4,4H20V20H4V4M6,8V18H18V8H6Z");
            }
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void MinimizeButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestoreButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close();
    }
}