using System.Windows;
using System.Windows.Controls;
using WinNotch.Core;

namespace WinNotch.Views;

public partial class TimerView : UserControl
{
    private readonly Countdown _timer;

    internal TimerView(Countdown timer)
    {
        InitializeComponent();
        _timer = timer;
        foreach (var minutes in new[] { 5, 10, 15, 25, 45, 60 })
        {
            var b = new Button { Content = $"{minutes} min", Style = (Style)FindResource("Chip"), Margin = new(4) };
            b.Click += (_, _) => timer.SetDuration(TimeSpan.FromMinutes(minutes));
            Presets.Children.Add(b);
        }
        Less.Click += (_, _) => timer.SetDuration(timer.Duration - TimeSpan.FromMinutes(1));
        More.Click += (_, _) => timer.SetDuration(timer.Duration + TimeSpan.FromMinutes(1));
        Go.Click += (_, _) => { if (timer.State == CountdownState.Running) timer.Pause(); else timer.Start(); };
        Stop.Click += (_, _) => timer.Reset();
        timer.Changed += Refresh;
        IsVisibleChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        Time.Text = Format.Remaining(_timer.Remaining);
        Go.Content = _timer.State switch { CountdownState.Running => "Pause", CountdownState.Paused => "Resume", _ => "Start" };
        Stop.Visibility = _timer.IsActive ? Visibility.Visible : Visibility.Collapsed;
        Lengths.IsEnabled = !_timer.IsActive;
    }
}
