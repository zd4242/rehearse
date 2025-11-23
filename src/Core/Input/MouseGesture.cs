using Avalonia.Input;

namespace Rehearse.Core.Input;

public record MouseGesture(MouseButton Button, KeyModifiers Modifiers = KeyModifiers.None)
{
    // Helper to match an event against this gesture
    public bool Matches(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        var properties = point.Properties;

        bool buttonMatch = Button switch
        {
            MouseButton.Left => properties.IsLeftButtonPressed,
            MouseButton.Right => properties.IsRightButtonPressed,
            MouseButton.Middle => properties.IsMiddleButtonPressed,
            MouseButton.XButton1 => properties.IsXButton1Pressed,
            MouseButton.XButton2 => properties.IsXButton2Pressed,
            _ => false
        };

        return buttonMatch && e.KeyModifiers == Modifiers;
    }
}