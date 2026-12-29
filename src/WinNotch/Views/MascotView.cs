using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Interop;

namespace WinNotch.Views;

/// <summary>The nine directions and nine reactions of one character. Only the last one used stays in memory.</summary>
internal sealed record MascotSprites(ImageSource[] Directions, ImageSource[] Reactions)
{
    private static (string Id, MascotSprites Sprites)? _last;

    public static MascotSprites Of(string id)
    {
        if (_last is { } l && l.Id == id) return l.Sprites;
        var sprites = new MascotSprites(Cut(id + "-directions"), Cut(id + "-reactions"));
        _last = (id, sprites);
        return sprites;
    }

    /// <summary>A small face looking straight ahead, for the picker.</summary>
    public static ImageSource Face(string id) => Cut(id + "-directions", 288)[Mascot.Ahead];

    private static ImageSource[] Cut(string name, int width = 0)
    {
        var sheet = new BitmapImage();
        sheet.BeginInit();
        sheet.UriSource = new($"pack://application:,,,/Assets/Mascots/{name}.png");
        sheet.CacheOption = BitmapCacheOption.OnLoad;
        sheet.DecodePixelWidth = width;
        sheet.EndInit();
        sheet.Freeze();
        var side = sheet.PixelWidth / 3;
        return [.. Enumerable.Range(0, 9).Select(i =>
        {
            var cell = new CroppedBitmap(sheet, new(i % 3 * side, i / 3 * side, side, side));
            cell.Freeze();
            return cell;
        })];
    }
}

/// <summary>
/// A character that turns its head toward the pointer and reacts when you click it. It does no work while it is not
/// visible, and nothing is redrawn unless its head turns. Only a large one breathes: on a small one it would not be
/// seen, and an endless animation keeps the whole window redrawing.
/// </summary>
internal sealed class MascotView : Grid
{
    /// <summary>The middle of the drawing inside its square cell, from the top. The space above is for hearts and sparkles.</summary>
    public const double VisualCentre = 0.43;
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(100), Slow = TimeSpan.FromMilliseconds(400);
    private const int Step = 130;

    private readonly Image _back = new(), _front = new();
    private readonly ScaleTransform _breath = new(), _squash = new();
    private readonly RotateTransform _tilt = new();
    private readonly TranslateTransform _sway = new();
    private readonly DispatcherTimer _watch = new() { Interval = Quick };
    private readonly List<AnimationClock> _breathing = [];
    private readonly BoopCounter _boops = new();
    private MascotSprites? _sprites;
    private string _character = "";
    private POINT _pointer;
    private int _still, _pose = Mascot.Ahead, _target = Mascot.Ahead, _turn, _reaction;
    private bool _reacting;

    public MascotView()
    {
        Background = Brushes.Transparent;   // clicks land anywhere on it
        var body = new Grid { RenderTransformOrigin = new(0.5, 0.8), RenderTransform = new TransformGroup { Children = { _squash, _breath, _tilt, _sway } } };
        foreach (var image in new[] { _back, _front })
        {
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            body.Children.Add(image);
        }
        Children.Add(body);
        _watch.Tick += (_, _) => Watch();
        IsVisibleChanged += (_, _) => OnVisible();
    }

    private static bool Moves => SystemParameters.ClientAreaAnimation;

    /// <summary>One of <see cref="Mascot.Characters"/>.</summary>
    public string Character
    {
        get => _character;
        set
        {
            if (value == _character) return;
            _character = value;
            _sprites = null;
            AutomationProperties.SetName(this, Mascot.NameOf(value));
            if (IsVisible) OnVisible();
        }
    }

    private void OnVisible()
    {
        foreach (var clock in _breathing) clock.Controller!.Remove();
        _breathing.Clear();
        _turn++;
        _reaction++;
        _reacting = false;
        if (!IsVisible || _character.Length == 0) { _watch.Stop(); return; }

        _sprites ??= MascotSprites.Of(_character);
        _pose = _target = Mascot.Ahead;
        _back.Source = null;
        _front.BeginAnimation(OpacityProperty, null);
        _front.Source = _sprites.Directions[_pose];
        _still = 0;
        _watch.Interval = Quick;
        _watch.Start();
        if (Width < 60 || !Moves) return;
        foreach (var (property, to) in new[] { (ScaleTransform.ScaleYProperty, 1.025), (ScaleTransform.ScaleXProperty, 0.99) })
        {
            var breath = new DoubleAnimation(1, to, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(breath, 15);
            var clock = breath.CreateClock();
            _breathing.Add(clock);
            _breath.ApplyAnimationClock(property, clock);
        }
    }

    // ---- Looking around ----

    private void Watch()
    {
        if (!Native.GetCursorPos(out var p)) return;
        if (p.X == _pointer.X && p.Y == _pointer.Y)
        {
            // Check less often while the mouse rests.
            if (++_still == 20) _watch.Interval = Slow;
            if (_still > 20) return;   // by now the notch has stopped moving too
        }
        else
        {
            (_pointer, _still) = (p, 0);
            _watch.Interval = Quick;
        }
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var centre = PointToScreen(new(ActualWidth / 2, ActualHeight * VisualCentre));
        var scale = target.TransformToDevice.M11;
        Look(Mascot.Direction((p.X - centre.X) / scale, (p.Y - centre.Y) / scale, _target));
    }

    private async void Look(int pose)
    {
        if (pose == _target) return;
        _target = pose;
        if (_reacting) return;   // it turns once the reaction is over
        var turn = ++_turn;
        if (!Moves) { _pose = pose; Show(_sprites!.Directions[pose], 0); return; }

        var path = Mascot.Path(_pose, pose);
        Lean(pose % 3 - _pose % 3, pose / 3 - _pose / 3, path.Count * Step + 180);
        foreach (var next in path)
        {
            _pose = next;
            Show(_sprites!.Directions[next], Step);
            await Task.Delay(Step);
            if (turn != _turn) return;
        }
    }

    /// <summary>Leans a little the way it turns, then settles.</summary>
    private void Lean(int across, int down, int milliseconds)
    {
        void Play(Animatable on, DependencyProperty property, double most)
        {
            var lean = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(milliseconds), FillBehavior = FillBehavior.Stop };
            lean.KeyFrames.Add(new EasingDoubleKeyFrame(most, KeyTime.FromPercent(0.4), new QuadraticEase()));
            lean.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
            on.BeginAnimation(property, lean);
        }
        Play(_sway, TranslateTransform.XProperty, across * ActualWidth * 0.035);
        Play(_sway, TranslateTransform.YProperty, down * ActualHeight * 0.025);
        Play(_tilt, RotateTransform.AngleProperty, across * 2.6);
    }

    private void Show(ImageSource image, int milliseconds)
    {
        if (_front.Source == image) return;
        _back.Source = milliseconds > 0 ? _front.Source : null;
        _front.Source = image;
        if (milliseconds == 0) return;
        // The new picture comes in over the old one, which leaves only once it is covered.
        var time = TimeSpan.FromMilliseconds(milliseconds);
        _front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { FillBehavior = FillBehavior.Stop });
        var leave = new DoubleAnimationUsingKeyFrames { Duration = time };
        leave.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        leave.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.5)));
        leave.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
        _back.BeginAnimation(OpacityProperty, leave);
    }

    // ---- Clicks ----

    /// <summary>A click: it squashes, blinks, then shows what it thinks of that.</summary>
    public async void Boop()
    {
        if (!IsVisible || _sprites is null) return;
        var payoff = _boops.Boop(DateTime.UtcNow);
        var reaction = ++_reaction;
        _reacting = true;
        _turn++;
        if (Moves) Squash();
        if (payoff != MascotReaction.Dizzy)
        {
            Show(_sprites.Reactions[(int)MascotReaction.Blink], Moves ? 60 : 0);
            await Task.Delay(120);
            if (reaction != _reaction) return;
        }
        Show(_sprites.Reactions[(int)payoff], Moves ? 120 : 0);
        await Task.Delay(payoff == MascotReaction.Dizzy ? 1100 : 560);
        if (reaction != _reaction) return;
        _reacting = false;
        _pose = _target;
        Show(_sprites.Directions[_pose], Moves ? 180 : 0);
    }

    private void Squash()
    {
        void Play(DependencyProperty property, params double[] values)
        {
            double[] times = [0.18, 0.45, 0.72, 1];
            var squash = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420), FillBehavior = FillBehavior.Stop };
            foreach (var (value, time) in values.Zip(times))
                squash.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(time), new SineEase { EasingMode = EasingMode.EaseInOut }));
            _squash.BeginAnimation(property, squash);
        }
        Play(ScaleTransform.ScaleXProperty, 1.10, 0.95, 1.03, 1);
        Play(ScaleTransform.ScaleYProperty, 0.86, 1.08, 0.97, 1);
    }
}
