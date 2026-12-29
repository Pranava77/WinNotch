using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WinNotch.Core;
using WinNotch.Interop;
using WinNotch.Services;

namespace WinNotch;

public partial class SettingsWindow : Window
{
    [System.Runtime.InteropServices.DllImport("dwmapi")]
    private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, in int value, int size);

    private readonly AppServices _app;

    /// <summary>A setting changed. Changes apply at once; there is no Save button.</summary>
    internal event Action? Applied;

    internal SettingsWindow(AppServices app)
    {
        InitializeComponent();
        _app = app;
        var s = app.Settings;
        Bind(ShowClockBox, s.ShowClock, v => s.ShowClock = v);
        Bind(VisualizerBox, s.ShowVisualizer, v => s.ShowVisualizer = v);
        Bind(HoverBox, s.ExpandOnHover, v => s.ExpandOnHover = v);
        Bind(FullscreenBox, s.HideInFullscreen, v => s.HideInFullscreen = v);
        Bind(MaximizedBox, s.ShrinkOverMaximized, v => s.ShrinkOverMaximized = v);
        Bind(HotkeyBox, s.Hotkey, v => s.Hotkey = v);
        Bind(StartupBox, Startup.Enabled, v => Startup.Enabled = v);
        Bind(VolumeBox, s.VolumePopup, v => s.VolumePopup = v);
        Bind(BrightnessBox, s.BrightnessPopup, v => s.BrightnessPopup = v);
        Bind(PowerBox, s.PowerAlerts, v => s.PowerAlerts = v);
        Bind(HeadphonesBox, s.HeadphoneAlerts, v => s.HeadphoneAlerts = v);
        Bind(CaptureBox, s.CaptureDots, v => s.CaptureDots = v);
        Bind(LyricsBox, s.Lyrics, v => s.Lyrics = v);
        Bind(SoundBox, s.TimerSound, v => s.TimerSound = v);
        Bind(ClipboardBox, s.ClipboardHistory, v => s.ClipboardHistory = v);
        Choose(StyleNotch, s.Style == NotchStyle.Notch, () => s.Style = NotchStyle.Notch);
        Choose(StyleIsland, s.Style == NotchStyle.Island, () => s.Style = NotchStyle.Island);

        Bind(MascotPillBox, s.MascotInPill, v => s.MascotInPill = v);
        Bind(MascotHomeBox, s.MascotOnHome, v => s.MascotOnHome = v);
        foreach (var id in Mascot.Characters)
        {
            var name = Mascot.NameOf(id);
            var choice = new RadioButton
            {
                Style = (Style)FindResource("Choice"), GroupName = "Mascot", Width = 62, Height = 60, Padding = new(0), ToolTip = name,
                Content = new Image { Source = Views.MascotSprites.Face(id), Width = 64, Height = 64, Margin = new(0, 4, 0, -8) },
            };
            System.Windows.Automation.AutomationProperties.SetName(choice, name);
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(choice, System.Windows.Media.BitmapScalingMode.HighQuality);
            Choose(choice, id == Mascot.Known(s.Mascot), () => s.Mascot = id);
            MascotList.Children.Add(choice);
        }

        var displays = DisplayInfo.All();
        var chosen = DisplayInfo.Find(s.Display);
        Displays.Visibility = displays.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (d, i) in displays.Select((d, i) => (d, i + 1)))
        {
            var choice = new RadioButton
            {
                Style = (Style)FindResource("Choice"), GroupName = "Display",
                Content = $"{i}: {d.Monitor.Width} × {d.Monitor.Height}{(d.Primary ? " (main)" : "")}",
            };
            Choose(choice, d == chosen, () => { s.Display = d.Primary ? null : d.Device; app.Brightness.Refresh(s.Display); });
            DisplayList.Children.Add(choice);
        }
        Bind(UpdateBox, s.AutoUpdate, v => s.AutoUpdate = v);
        UpdateButton.Click += async (_, _) => { if (app.Updates.Status == UpdateStatus.Ready) app.Updates.Install(); else await app.Updates.Check(); };
        app.Updates.Changed += ShowUpdate;
        Closed += (_, _) => app.Updates.Changed -= ShowUpdate;
        ShowUpdate();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, 1, 4);   // dark title bar
    }

    private void ShowUpdate()
    {
        var u = _app.Updates;
        VersionText.Text = $"Version {typeof(App).Assembly.GetName().Version?.ToString(3)}. " + u.Status switch
        {
            UpdateStatus.UpToDate => "",
            UpdateStatus.Checking => "Looking for updates…",
            UpdateStatus.Downloading => $"Downloading {u.NewVersion}…",
            UpdateStatus.Ready => $"{u.NewVersion} is ready to install.",
            UpdateStatus.Failed => "Could not get the update. Check your connection and try again.",
            _ => "This copy does not update itself. Install it with the setup file to get updates.",
        };
        UpdateButton.Content = u.Status == UpdateStatus.Ready ? "Restart and update" : "Check now";
        UpdateButton.Visibility = u.Status == UpdateStatus.Off ? Visibility.Collapsed : Visibility.Visible;
        UpdateButton.IsEnabled = u.Status is not (UpdateStatus.Checking or UpdateStatus.Downloading);
    }

    private void Bind(CheckBox box, bool value, Action<bool> set)
    {
        box.IsChecked = value;
        box.Click += (_, _) => { set(box.IsChecked == true); Apply(); };
    }

    private void Choose(RadioButton button, bool selected, Action set)
    {
        button.IsChecked = selected;
        button.Checked += (_, _) => { set(); Apply(); };
    }

    private void Apply()
    {
        _app.SaveSettings();
        Applied?.Invoke();
    }
}
