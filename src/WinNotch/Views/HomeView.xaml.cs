using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinNotch.Core;

namespace WinNotch.Views;

public partial class HomeView : UserControl
{
    private readonly Services.IMediaService _media;
    private readonly Services.VolumeService _volume;
    private readonly Services.BrightnessService _brightness;
    private readonly Services.MicrophoneService _microphone;
    private readonly Services.AwakeService _awake;
    private static readonly Brush Red = Frozen(0xD7, 0x2C, 0x23), Orange = Frozen(0xFF, 0x9F, 0x0A);
    private readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };

    internal HomeView(Services.IMediaService media, Services.VolumeService volume, Services.BrightnessService brightness,
        Services.MicrophoneService microphone, Services.AwakeService awake)
    {
        InitializeComponent();
        (_media, _volume, _brightness, _microphone, _awake) = (media, volume, brightness, microphone, awake);

        PlayButton.Click += (_, _) => media.PlayPause();
        NextButton.Click += (_, _) => media.Next();
        PreviousButton.Click += (_, _) => media.Previous();
        MascotTile.Click += (_, _) => Mascot.Boop();
        MuteButton.Click += (_, _) => volume.ToggleMute();
        Volume.Moved += volume.SetLevel;
        // Not Click, which screen readers do not raise on a switch.
        MicButton.Checked += (_, _) => { if (!microphone.Muted) microphone.Toggle(); };
        MicButton.Unchecked += (_, _) => { if (microphone.Muted) microphone.Toggle(); };
        AwakeButton.Checked += (_, _) => { if (!awake.On) awake.On = true; };
        AwakeButton.Unchecked += (_, _) => { if (awake.On) awake.On = false; };
        Brightness.Moved += brightness.SetLevel;
        Seek.Moved += f => Elapsed.Text = Format.Position((_media.Current?.Duration ?? default) * f);
        Seek.Released += f => { if (_media.Current is { CanSeek: true } m) media.Seek(m.Duration * f); };

        media.Changed += Refresh;
        volume.Changed += Refresh;
        brightness.Changed += Refresh;
        microphone.Changed += Refresh;
        awake.Changed += Refresh;
        _second.Tick += (_, _) => ShowPosition();
        IsVisibleChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Shows this character, or none.</summary>
    internal void ShowMascot(string? character)
    {
        MascotTile.Visibility = character is null ? Visibility.Collapsed : Visibility.Visible;
        if (character is null) return;
        Mascot.Character = character;
        System.Windows.Automation.AutomationProperties.SetName(MascotTile, Core.Mascot.NameOf(character));
    }

    private void Refresh()
    {
        if (!IsVisible) { _second.Stop(); return; }

        var m = _media.Current;
        Player.Visibility = m is null ? Visibility.Collapsed : Visibility.Visible;
        Nothing.Visibility = m is null ? Visibility.Visible : Visibility.Collapsed;
        if (m is not null)
        {
            TitleText.Text = m.Title.Length > 0 ? m.Title : "Unknown title";
            ArtistText.Text = m.Artist;
            Art.ImageSource = m.Art;
            PlayIcon.Data = (Geometry)FindResource(m.Playing ? "Pause" : "Play");
            Seek.IsEnabled = m.CanSeek;
            ShowPosition();
        }
        // The clock is needed only while a moving position is on screen.
        if (m is { Playing: true }) _second.Start(); else _second.Stop();

        VolumeRow.Visibility = _volume.Available ? Visibility.Visible : Visibility.Collapsed;
        VolumeIcon.Data = (Geometry)FindResource(_volume.Muted ? "Muted" : "Speaker");
        Volume.Show(_volume.Level);
        Volume.Opacity = _volume.Muted ? 0.45 : 1;
        BrightnessRow.Visibility = _brightness.Available ? Visibility.Visible : Visibility.Collapsed;
        Brightness.Show(_brightness.Level);

        MicButton.Visibility = _microphone.Available ? Visibility.Visible : Visibility.Collapsed;
        ShowSwitch(MicButton, _microphone.Muted, Red, Brushes.White);
        MicIcon.Data = (Geometry)FindResource(_microphone.Muted ? "MicOff" : "Mic");
        MicText.Text = _microphone.Muted ? "Muted" : "Mic on";
        MicButton.ToolTip = _microphone.Muted ? "Your microphone is off in every app. Click to turn it on." : "Mute your microphone in every app";
        ShowSwitch(AwakeButton, _awake.On, Orange, Brushes.Black);
        AwakeText.Text = _awake.On ? "Awake" : "Can sleep";
        AwakeButton.ToolTip = _awake.On ? "The PC and screen stay on. Click to let them sleep again." : "Keep the PC and screen on";
    }

    private void ShowSwitch(System.Windows.Controls.Primitives.ToggleButton button, bool on, Brush back, Brush text)
    {
        button.IsChecked = on;
        button.Background = on ? back : (Brush)FindResource("Fill");
        button.Foreground = on ? text : Brushes.White;
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

    private void ShowPosition()
    {
        if (_media.Current is not { } m || Seek.Dragging) return;
        var known = m.Duration > TimeSpan.Zero;
        Seek.Visibility = known ? Visibility.Visible : Visibility.Hidden;
        Elapsed.Text = known ? Format.Position(m.CurrentPosition) : "";
        Total.Text = known ? Format.Position(m.Duration) : "";
        Seek.Show(known ? m.CurrentPosition / m.Duration : 0);
    }
}
