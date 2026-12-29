using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinNotch.Core;

namespace WinNotch.Views;

internal sealed class SpringEase(double damping) : IEasingFunction
{
    public double Ease(double t) => Spring.Value(t, damping);
}

/// <summary>
/// Draws the black body and hands its outline to the content as a clip. Only this drawing changes while the
/// notch animates: no window is resized and no layout runs, which is what keeps it smooth.
/// </summary>
internal sealed class NotchSurface : FrameworkElement
{
    private static readonly Brush Body = Frozen(new SolidColorBrush(Colors.Black));
    private static readonly Brush HitOnly = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
    private static readonly Pen Edge = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)), 1));

    public static readonly DependencyProperty BodyWidthProperty = Register(nameof(BodyWidth));
    public static readonly DependencyProperty BodyHeightProperty = Register(nameof(BodyHeight));
    public static readonly DependencyProperty RadiusProperty = Register(nameof(Radius));

    public double BodyWidth { get => (double)GetValue(BodyWidthProperty); set => SetValue(BodyWidthProperty, value); }
    public double BodyHeight { get => (double)GetValue(BodyHeightProperty); set => SetValue(BodyHeightProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>A free-floating pill instead of a shape that hangs from the screen edge.</summary>
    public bool Floating { get; set; }
    public const double FloatingGap = 8;
    public UIElement? ClipTarget { get; set; }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(name, typeof(double), typeof(NotchSurface),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>How the outline would move to this size. Things that ride along on its edge use the same motion.</summary>
    public (TimeSpan Time, IEasingFunction Ease) MotionTo(NotchSize size, bool animate)
    {
        // Growing bounces slightly; shrinking settles without a bounce.
        var growing = size.Width * size.Height > BodyWidth * BodyHeight;
        return (TimeSpan.FromMilliseconds(!animate ? 0 : growing ? 460 : 340), new SpringEase(growing ? 0.78 : 1));
    }

    public void AnimateTo(NotchSize size, bool animate)
    {
        var (time, ease) = MotionTo(size, animate);
        foreach (var (property, to) in new[] { (BodyWidthProperty, size.Width), (BodyHeightProperty, size.Height), (RadiusProperty, size.Radius) })
        {
            if (time == TimeSpan.Zero) { BeginAnimation(property, null); SetValue(property, to); }
            else BeginAnimation(property, new DoubleAnimation(to, time) { EasingFunction = ease });
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = Math.Max(0, BodyWidth), h = Math.Max(0, BodyHeight), x = (ActualWidth - w) / 2, top = Floating ? FloatingGap : 0;
        if (h < 0.5) { if (ClipTarget is not null) ClipTarget.Clip = Geometry.Empty; return; }
        var r = Math.Min(Radius, Math.Min(w, h) / 2);
        Geometry shape;
        if (Floating)
        {
            shape = new RectangleGeometry(new Rect(x, top, w, h), r, r);
            // Reach up to the screen edge so a pointer thrown to the top still lands on the notch.
            dc.DrawRectangle(HitOnly, null, new Rect(x, 0, w, top));
        }
        else
        {
            var flare = Math.Min(8, h / 2);
            r = Math.Min(Radius, h - flare);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                var corner = new Size(r, r);
                var ear = new Size(flare, flare);
                c.BeginFigure(new(x - flare, 0), true, true);
                c.ArcTo(new(x, flare), ear, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new(x, h - r), true, true);
                c.ArcTo(new(x + r, h), corner, 0, false, SweepDirection.Counterclockwise, true, true);
                c.LineTo(new(x + w - r, h), true, true);
                c.ArcTo(new(x + w, h - r), corner, 0, false, SweepDirection.Counterclockwise, true, true);
                c.LineTo(new(x + w, flare), true, true);
                c.ArcTo(new(x + w + flare, 0), ear, 0, false, SweepDirection.Clockwise, true, true);
            }
            shape = g;
        }
        shape.Freeze();
        dc.DrawGeometry(Body, Edge, shape);
        if (ClipTarget is not null) ClipTarget.Clip = shape;
    }
}

/// <summary>The part of a timer that is left, drawn as an arc.</summary>
internal sealed class ProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double),
        typeof(ProgressRing), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get; set; } = 2.5;
    public Brush Stroke { get; set; } = Brushes.Orange;

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2, cx = ActualWidth / 2, cy = ActualHeight / 2;
        if (r <= 0) return;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), Thickness), new(cx, cy), r, r);
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var v = Math.Clamp(Value, 0, 1);
        if (v >= 0.9999) { dc.DrawEllipse(null, pen, new(cx, cy), r, r); return; }
        if (v <= 0) return;
        var a = v * 2 * Math.PI;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(cx, cy - r), false, false);
            c.ArcTo(new(cx + r * Math.Sin(a), cy - r * Math.Cos(a)), new Size(r, r), 0, v > 0.5, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, g);
    }
}
