using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinNotch.Core;

namespace WinNotch.Views;

/// <summary>
/// A ruler of minutes that slides under a fixed pointer. Drag it, flick it, click a mark, scroll, or use the arrow keys.
/// While the timer runs it slides toward zero and the time that is left is coloured.
/// </summary>
internal sealed class TimeRuler : RangeBase
{
    private const double Spacing = 11, Top = 14, Bottom = 40;
    private static readonly Brush Accent = Colour(0xFF, 0x9F, 0x0A), Dim = Colour(0xA6, 0xA6, 0xAE), Faint = Colour(0x5A, 0x5A, 0x63);
    private static readonly Pen AccentPen = Line(Accent, 2), WhitePen = Line(Brushes.White, 2), FaintPen = Line(Faint, 2), PointerPen = Line(Accent, 3);
    private static readonly Typeface Font = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private readonly Dictionary<(int, bool), FormattedText> _labels = [];
    private double _dpi, _pressedAt, _pressedValue, _lastX, _speed;
    private int _lastTime;
    private bool _dragged, _running;

    /// <summary>The user chose this many minutes.</summary>
    public event Action<int>? Chosen;

    public TimeRuler()
    {
        Minimum = Countdown.Minimum.TotalMinutes;
        Maximum = Countdown.Maximum.TotalMinutes;
        SmallChange = 1;
        LargeChange = 5;
        Height = 64;
        Cursor = Cursors.SizeWE;
        FocusVisualStyle = (Style)Application.Current.FindResource("Focus");
    }

    private static Brush Colour(byte r, byte g, byte b) { var c = new SolidColorBrush(Color.FromRgb(r, g, b)); c.Freeze(); return c; }

    private static Pen Line(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>Follows the timer, unless the user is moving it.</summary>
    public void Show(TimeSpan time, bool running)
    {
        if (running != _running)
        {
            _running = running;
            Cursor = running ? Cursors.Arrow : Cursors.SizeWE;
            Focusable = !running;
            if (running) { ReleaseMouseCapture(); BeginAnimation(ValueProperty, null); }
            InvalidateVisual();
        }
        // The last minute has to reach zero, below what can be chosen.
        Minimum = running || time < Countdown.Minimum ? 0 : Countdown.Minimum.TotalMinutes;
        if (!IsMouseCaptured && !HasAnimatedProperties) Value = time.TotalMinutes;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
        if (!_running && IsMouseCaptured) Chosen?.Invoke((int)Math.Round(newValue));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RangeBaseAutomationPeer(this);

    // ---- Moving it ----

    private double Nearest(double value) => Math.Clamp(Math.Round(value), Countdown.Minimum.TotalMinutes, Maximum);

    private void SlideTo(double value)
    {
        value = Nearest(value);
        var from = Value;
        BeginAnimation(ValueProperty, null);
        Value = value;
        Chosen?.Invoke((int)value);   // at once, so pressing Start during the slide starts the right length
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(from - value) < 0.01) return;
        var slide = new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(Math.Clamp(180 + Math.Abs(from - value) * 12, 180, 600)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop,
        };
        BeginAnimation(ValueProperty, slide);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_running) return;
        var now = Value;
        CaptureMouse();
        BeginAnimation(ValueProperty, null);
        Value = now;
        (_pressedAt, _pressedValue, _lastX, _lastTime, _speed, _dragged) = (e.GetPosition(this).X, now, e.GetPosition(this).X, e.Timestamp, 0, false);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var x = e.GetPosition(this).X;
        if (!_dragged && Math.Abs(x - _pressedAt) < 3) return;
        _dragged = true;
        var passed = e.Timestamp - _lastTime;
        if (passed > 0)
        {
            _speed = _speed * 0.4 + (_lastX - x) / Spacing / passed * 0.6;   // minutes for each millisecond
            (_lastX, _lastTime) = (x, e.Timestamp);
        }
        Value = Math.Clamp(_pressedValue + (_pressedAt - x) / Spacing, Countdown.Minimum.TotalMinutes, Maximum);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        // A click goes to the mark under it. A flick carries on; a drag that had stopped does not.
        if (!_dragged) SlideTo(Value + (_pressedAt - ActualWidth / 2) / Spacing);
        else SlideTo(Value + (e.Timestamp - _lastTime < 60 ? Math.Clamp(_speed * 150, -30, 30) : 0));
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_running && Value != Math.Round(Value)) SlideTo(Value);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_running) return;
        SlideTo(Nearest(Value) + Math.Sign(e.Delta));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double? to = e.Key switch
        {
            Key.Left or Key.Down => Nearest(Value) - SmallChange,
            Key.Right or Key.Up => Nearest(Value) + SmallChange,
            Key.PageDown => Nearest(Value) - LargeChange,
            Key.PageUp => Nearest(Value) + LargeChange,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (_running || to is null) return;
        SlideTo(to.Value);
        e.Handled = true;
    }

    // ---- Drawing ----

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, middle = w / 2, value = Value;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi != _dpi) { _dpi = dpi; _labels.Clear(); }

        var reach = middle / Spacing;
        for (var m = Math.Max(0, (int)Math.Ceiling(value - reach)); m <= Math.Min(Maximum, value + reach); m++)
        {
            var x = middle + (m - value) * Spacing;
            var fade = Math.Min(1, Math.Min(x, w - x) / (w * 0.14));
            if (fade <= 0.02) continue;
            var left = _running && m <= value;
            var major = m % 5 == 0;
            dc.PushOpacity(fade);
            dc.DrawLine(left ? AccentPen : major ? WhitePen : FaintPen, new(x, major ? Top : Top + 6), new(x, Bottom));
            if (major)
            {
                var label = Label(m, left);
                dc.DrawText(label, new(x - label.Width / 2, Bottom + 6));
            }
            dc.Pop();
        }
        dc.DrawLine(PointerPen, new(middle, 6), new(middle, Bottom + 2));
        var tip = new StreamGeometry();
        using (var c = tip.Open()) { c.BeginFigure(new(middle - 6, 0), true, true); c.LineTo(new(middle + 6, 0), false, false); c.LineTo(new(middle, 9), false, false); }
        dc.DrawGeometry(Accent, null, tip);
    }

    private FormattedText Label(int minutes, bool accent)
    {
        if (_labels.TryGetValue((minutes, accent), out var label)) return label;
        if (_labels.Count > 200) _labels.Clear();
        return _labels[(minutes, accent)] = new(Format.Mark(minutes), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 12, accent ? Accent : Dim, _dpi);
    }
}

/// <summary>A tiny ruler for the closed notch: one coloured mark for each ninth of the time that is left.</summary>
internal sealed class MiniRuler : FrameworkElement
{
    private const int Marks = 9;
    private static readonly Pen Left = Line(0xFF, 0x9F, 0x0A), Gone = Line(0x5A, 0x5A, 0x63);
    private int _left = -1;

    private static Pen Line(byte r, byte g, byte b)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(r, g, b)), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>1 when the timer has just started, 0 when it is over.</summary>
    public void Show(double fraction)
    {
        var left = (int)Math.Ceiling(fraction * Marks);
        if (left == _left) return;
        _left = left;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var step = (ActualWidth - 2) / (Marks - 1);
        for (var i = 0; i < Marks; i++)
            dc.DrawLine(i < _left ? Left : Gone, new(1 + i * step, i % 4 == 0 ? 1 : 4), new(1 + i * step, ActualHeight - 1));
    }
}
