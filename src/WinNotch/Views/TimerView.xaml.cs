using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WinNotch.Core;

namespace WinNotch.Views;

public partial class TimerView : UserControl
{
    private const double MarkWidth = 46;
    internal static readonly Brush BreakGreen = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
    private readonly Countdown _timer;
    private readonly FocusTimer _focus;
    private readonly Border[] _marks = new Border[FocusTimer.Rounds];

    /// <summary>Rounds or not, or their length, was changed here.</summary>
    internal event Action? FocusChosen;

    internal TimerView(Countdown timer, FocusTimer focus)
    {
        InitializeComponent();
        (_timer, _focus) = (timer, focus);
        Ruler.Chosen += minutes => { if (!focus.On && (minutes != timer.Duration.TotalMinutes || timer.State == CountdownState.Finished)) timer.SetDuration(TimeSpan.FromMinutes(minutes)); };
        Go.Click += (_, _) =>
        {
            if (timer.State == CountdownState.Running) timer.Pause();
            else if (focus.On && timer.State == CountdownState.Finished) focus.StartNextRound();
            else timer.Start();
        };
        Stop.Click += (_, _) => { if (focus.On) focus.Reset(); else timer.Reset(); };
        SkipBreak.Click += (_, _) => focus.StartNextRound();
        FocusSwitch.IsChecked = focus.On;
        FocusSwitch.Checked += (_, _) => SetFocus(true);
        FocusSwitch.Unchecked += (_, _) => SetFocus(false);
        for (var i = 0; i < _marks.Length; i++)
        {
            _marks[i] = new() { Height = 6, CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left };
            RoundMarks.Children.Add(new Border { Width = MarkWidth, Height = 6, CornerRadius = new(3), Margin = new(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x41)), Child = _marks[i] });
        }
        foreach (var plan in FocusTimer.Plans)
        {
            var choice = new RadioButton { Style = (Style)FindResource("Tab"), GroupName = "FocusPlan", Width = 68, Height = 30, Content = $"{plan.Work} / {plan.Break}", ToolTip = $"{plan.Work} minutes of work, {plan.Break} minutes of break" };
            AutomationProperties.SetName(choice, (string)choice.ToolTip);
            choice.IsChecked = plan == focus.Plan;
            choice.Checked += (_, _) => { focus.Choose(plan); FocusChosen?.Invoke(); Refresh(); };
            PlanChoices.Children.Add(choice);
        }
        timer.Changed += Refresh;
        IsVisibleChanged += (_, _) => Refresh();
        Refresh();
    }

    private void SetFocus(bool on)
    {
        if (on == _focus.On) return;
        _focus.On = on;
        FocusChosen?.Invoke();
        Refresh();
    }

    private void Refresh()
    {
        if (!IsVisible) return;
        var running = _timer.State == CountdownState.Running;
        var idle = _timer.State == CountdownState.Idle;
        var work = _focus.Phase == FocusPhase.Work;
        var name = running ? "Pause" : _timer.State == CountdownState.Paused ? "Resume" : "Start";
        var ends = $"{DateTime.Now + _timer.Remaining:t}";
        Time.Text = Format.Remaining(_timer.Remaining);
        Note.Text = "   " + (_timer.State switch
        {
            CountdownState.Running => !_focus.On ? $"Ends at {ends}" : work ? $"Work until {ends}" : $"Break until {ends}",
            CountdownState.Paused => "Paused",
            CountdownState.Finished => _focus.On ? "The break is over" : "Time's up",
            _ => _focus.On ? $"Then a break of {(_focus.Round == FocusTimer.Rounds ? _focus.Plan.LongBreak : _focus.Plan.Break)} minutes" : "Drag the ruler to set",
        });
        GoIcon.Data = (Geometry)FindResource(running ? "Pause" : "Play");
        Go.Background = _focus.On && !work && _timer.IsActive ? BreakGreen : (Brush)FindResource("Accent");
        Go.ToolTip = name;
        AutomationProperties.SetName(Go, name + " timer");
        Stop.Visibility = idle && (!_focus.On || _focus.Round == 1) ? Visibility.Collapsed : Visibility.Visible;
        // A countdown that is going on belongs to one or the other.
        FocusSwitch.Visibility = _timer.IsActive ? Visibility.Collapsed : Visibility.Visible;
        FocusSwitch.Background = (Brush)FindResource(_focus.On ? "Accent" : "Fill");
        FocusSwitch.Foreground = _focus.On ? Brushes.Black : Brushes.White;
        Ruler.Visibility = _focus.On ? Visibility.Collapsed : Visibility.Visible;
        FocusPanel.Visibility = _focus.On ? Visibility.Visible : Visibility.Collapsed;
        if (!_focus.On) { Ruler.Show(_timer.Remaining, _timer.IsActive); return; }
        PlanChoices.Visibility = idle && _focus.Round == 1 ? Visibility.Visible : Visibility.Collapsed;
        SkipBreak.Visibility = !work && _timer.IsActive ? Visibility.Visible : Visibility.Collapsed;
        RoundText.Text = work ? $"Round {_focus.Round} of {FocusTimer.Rounds}" : _focus.Phase == FocusPhase.LongBreak ? "All rounds done. Long break" : $"Break after round {_focus.Round} of {FocusTimer.Rounds}";
        for (var i = 0; i < _marks.Length; i++)
        {
            var done = i + 1 < _focus.Round || (i + 1 == _focus.Round && !work) ? 1 : i + 1 == _focus.Round && !idle ? 1 - _timer.Fraction : 0;
            _marks[i].Width = MarkWidth * done;
            _marks[i].Background = (Brush)FindResource("Accent");
        }
    }
}
