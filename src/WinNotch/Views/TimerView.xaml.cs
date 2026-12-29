using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WinNotch.Core;

namespace WinNotch.Views;

public partial class TimerView : UserControl
{
    private readonly Countdown _timer;

    internal TimerView(Countdown timer)
    {
        InitializeComponent();
        _timer = timer;
        Ruler.Chosen += minutes => { if (minutes != timer.Duration.TotalMinutes || timer.State == CountdownState.Finished) timer.SetDuration(TimeSpan.FromMinutes(minutes)); };
        Go.Click += (_, _) => { if (timer.State == CountdownState.Running) timer.Pause(); else timer.Start(); };
        Stop.Click += (_, _) => timer.Reset();
        timer.Changed += Refresh;
        IsVisibleChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        if (!IsVisible) return;
        var running = _timer.State == CountdownState.Running;
        var name = running ? "Pause" : _timer.State == CountdownState.Paused ? "Resume" : "Start";
        Time.Text = Format.Remaining(_timer.Remaining);
        Note.Text = "   " + _timer.State switch
        {
            CountdownState.Running => $"Ends at {DateTime.Now + _timer.Remaining:t}",
            CountdownState.Paused => "Paused",
            CountdownState.Finished => "Time's up",
            _ => "Drag the ruler to set",
        };
        GoIcon.Data = (Geometry)FindResource(running ? "Pause" : "Play");
        Go.ToolTip = name;
        AutomationProperties.SetName(Go, name + " timer");
        Stop.Visibility = _timer.State == CountdownState.Idle ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        Ruler.Show(_timer.Remaining, _timer.IsActive);
    }
}
