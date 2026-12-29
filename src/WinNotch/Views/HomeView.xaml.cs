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
    private readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };

    internal HomeView(Services.IMediaService media, Services.VolumeService volume, Services.BrightnessService brightness)
    {
        InitializeComponent();
        (_media, _volume, _brightness) = (media, volume, brightness);

        PlayButton.Click += (_, _) => media.PlayPause();
        NextButton.Click += (_, _) => media.Next();
        PreviousButton.Click += (_, _) => media.Previous();
        MascotTile.Click += (_, _) => Mascot.Boop();
        MuteButton.Click += (_, _) => volume.ToggleMute();
        Volume.Moved += volume.SetLevel;
        Brightness.Moved += brightness.SetLevel;
        Seek.Moved += f => Elapsed.Text = Format.Position((_media.Current?.Duration ?? default) * f);
        Seek.Released += f => { if (_media.Current is { CanSeek: true } m) media.Seek(m.Duration * f); };

        media.Changed += Refresh;
        volume.Changed += Refresh;
        brightness.Changed += Refresh;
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
    }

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
