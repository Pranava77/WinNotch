using System.Windows.Controls;
using System.Windows.Input;

namespace WinNotch.Views;

/// <summary>A slider that jumps to the pointer and follows it from anywhere on the bar.</summary>
public sealed class PillSlider : Slider
{
    private bool _silent;

    /// <summary>The person moved the slider. Not raised for <see cref="Show"/>.</summary>
    public event Action<double>? Moved;
    /// <summary>The person let go of the slider.</summary>
    public event Action<double>? Released;
    public bool Dragging => IsMouseCaptured;

    /// <summary>Displays a value without reporting it as a change made by the person.</summary>
    public void Show(double value)
    {
        if (Dragging) return;
        _silent = true;
        Value = value;
        _silent = false;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (_silent) return;
        Moved?.Invoke(newValue);
        if (!Dragging) Released?.Invoke(newValue);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        Follow(e);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) Follow(e); }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        ReleaseMouseCapture();
        Released?.Invoke(Value);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Value += Math.Sign(e.Delta) * SmallChange;
        e.Handled = true;
    }

    private void Follow(MouseEventArgs e)
    {
        if (ActualWidth > 0) Value = Minimum + Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1) * (Maximum - Minimum);
    }
}
