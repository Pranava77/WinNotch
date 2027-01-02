using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WinNotch.Core;
using WinNotch.Interop;
using WinNotch.Services;

namespace WinNotch;

public partial class SettingsWindow : Window
{
    private readonly AppServices _app;

    /// <summary>A setting changed. Changes apply at once; there is no Save button.</summary>
    internal event Action? Applied;

    internal SettingsWindow(AppServices app)
    {
        InitializeComponent();
        _app = app;
        foreach (var (tab, page) in new (RadioButton, FrameworkElement)[] { (LookTab, LookPage), (MascotTab, MascotPage), (BehaviourTab, BehaviourPage),
            (AlertsTab, AlertsPage), (ExtrasTab, ExtrasPage), (MacTab, MacPage), (UpdatesTab, UpdatesPage) })
        {
            tab.Checked += (_, _) => { page.Visibility = Visibility.Visible; Scroll.ScrollToTop(); };
            tab.Unchecked += (_, _) => page.Visibility = Visibility.Collapsed;
        }
        LookTab.IsChecked = true;
        MakerButton.Click += (_, _) => OpenSite("https://www.webfixus.com");
        var s = app.Settings;
        Bind(ShowClockBox, s.ShowClock, v => s.ShowClock = v);
        Bind(VisualizerBox, s.ShowVisualizer, v => s.ShowVisualizer = v);
        Bind(HoverBox, s.ExpandOnHover, v => s.ExpandOnHover = v);
        Bind(FullscreenBox, s.HideInFullscreen, v => s.HideInFullscreen = v);
        Bind(MaximizedBox, s.ShrinkOverMaximized, v => s.ShrinkOverMaximized = v);
        Bind(HotkeyBox, s.Hotkey, v => s.Hotkey = v);
        Bind(MicHotkeyBox, s.MicrophoneHotkey, v => s.MicrophoneHotkey = v);
        Bind(StartupBox, Startup.Enabled, v => Startup.Enabled = v);
        Bind(VolumeBox, s.VolumePopup, v => s.VolumePopup = v);
        Bind(BrightnessBox, s.BrightnessPopup, v => s.BrightnessPopup = v);
        Bind(PowerBox, s.PowerAlerts, v => s.PowerAlerts = v);
        Bind(HeadphonesBox, s.HeadphoneAlerts, v => s.HeadphoneAlerts = v);
        Bind(CaptureBox, s.CaptureDots, v => s.CaptureDots = v);
        Bind(DownloadsBox, s.DownloadAlerts, v => s.DownloadAlerts = v);
        Bind(NotificationsBox, s.Notifications, v => s.Notifications = v);
        NotificationsAllow.Click += (_, _) => Views.MessagesView.OpenPrivacySettings();
        app.Notifications.Changed += ShowNotifications;
        Closed += (_, _) => app.Notifications.Changed -= ShowNotifications;
        ShowNotifications();
        Bind(LyricsBox, s.Lyrics, v => s.Lyrics = v);
        Bind(WeatherBox, s.Weather, v => { s.Weather = v; ShowPlace(); });
        Choose(CelsiusChoice, !WeatherService.UsesFahrenheit(s), () => s.Fahrenheit = false);
        Choose(FahrenheitChoice, WeatherService.UsesFahrenheit(s), () => s.Fahrenheit = true);
        CityButton.Click += (_, _) => FindCity();
        CityBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) FindCity(); };
        ShowPlace();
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
        var drop = app.Drop;
        ForgetButton.Click += (_, _) => drop.Forget();
        AddressButton.Click += (_, _) => PairByAddress();
        AddressBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) PairByAddress(); };
        PairCancel.Click += (_, _) => drop.CancelPairing();
        PairConfirm.Click += (_, _) => drop.ConfirmPairing();
        ControlBox.Checked += (_, _) => drop.MacMayControl = true;
        ControlBox.Unchecked += (_, _) => drop.MacMayControl = false;
        ShareBox.Checked += (_, _) => { drop.ShareClipboard = true; ShowMac(); };
        ShareBox.Unchecked += (_, _) => { drop.ShareClipboard = false; ShowMac(); };
        drop.Changed += ShowMac;
        drop.Look(true);
        Closed += (_, _) => { drop.Changed -= ShowMac; drop.CancelPairing(); drop.Look(false); };
        ShowMac();
        Bind(UpdateBox, s.AutoUpdate, v => s.AutoUpdate = v);
        UpdateBox.Checked += (_, _) => ShowUpdate();   // the text of a waiting update depends on it
        UpdateBox.Unchecked += (_, _) => ShowUpdate();
        UpdateButton.Click += (_, _) => PressUpdate();
        app.Updates.Changed += ShowUpdate;
        Closed += (_, _) => app.Updates.Changed -= ShowUpdate;
        ShowUpdate();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.UseDarkTitle(new WindowInteropHelper(this).Handle);
    }

    private string? _quietShown;

    private void ShowNotifications()
    {
        var (s, n) = (_app.Settings, _app.Notifications);
        NotificationsRefused.Visibility = s.Notifications && n.Refused ? Visibility.Visible : Visibility.Collapsed;
        var apps = n.Apps.Union(s.QuietApps, StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        QuietPanel.Visibility = s.Notifications && !n.Refused && apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_quietShown == (_quietShown = string.Join('\n', apps))) return;   // keep the keyboard where it is
        QuietList.Children.Clear();
        foreach (var app in apps)
        {
            var choice = new System.Windows.Controls.Primitives.ToggleButton { Style = (Style)FindResource("AppChoice"), Content = app, IsChecked = !s.QuietApps.Contains(app, StringComparer.CurrentCultureIgnoreCase) };
            choice.Checked += (_, _) => { s.QuietApps.RemoveAll(q => string.Equals(q, app, StringComparison.CurrentCultureIgnoreCase)); Apply(); };
            choice.Unchecked += (_, _) => { s.QuietApps.Add(app); Apply(); };
            QuietList.Children.Add(choice);
        }
    }

    private void ShowPlace()
    {
        var s = _app.Settings;
        WeatherSetup.Visibility = s.Weather ? Visibility.Visible : Visibility.Collapsed;
        PlaceText.Text = s.WeatherPlace is { } p ? $"Showing {p.Name}. To change it, type another city:" : "Type your city:";
    }

    private async void FindCity()
    {
        var city = CityBox.Text.Trim();
        if (city.Length == 0) return;
        CityButton.IsEnabled = false;
        CityList.Children.Clear();
        CityProblem.Visibility = Visibility.Collapsed;
        var found = await _app.Weather.Find(city);
        CityButton.IsEnabled = true;
        if (found is not { Count: > 0 })
        {
            CityProblem.Text = found is null ? "Could not reach Open-Meteo.com. Check your connection and try again." : $"No city called \u201c{city}\u201d was found. Check the spelling.";
            CityProblem.Visibility = Visibility.Visible;
            return;
        }
        foreach (var place in found)
        {
            var button = new Button { Style = (Style)FindResource("Chip"), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0A, 0x84, 0xFF)), Content = place.Name, Margin = new(0, 0, 6, 6) };
            button.Click += (_, _) => { _app.Settings.WeatherPlace = place; CityList.Children.Clear(); CityBox.Clear(); ShowPlace(); Apply(); };
            CityList.Children.Add(button);
        }
    }

    private void PairByAddress()
    {
        var text = AddressBox.Text.Trim();
        if (text.Length == 0) return;
        // An IPv6 address has several colons; a port comes after a single one.
        var parts = text.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[1], out var port) && port is > 0 and < 65536) _app.Drop.Pair(parts[0], port);
        else _app.Drop.Pair(text, DropService.DefaultPort);
    }

    private void ShowMac()
    {
        var drop = _app.Drop;
        static Visibility If(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
        PairPanel.Visibility = If(drop.Step != PairingStep.None);
        PairedPanel.Visibility = If(drop.Step == PairingStep.None && drop.MacName is not null);
        FindPanel.Visibility = If(drop.Step == PairingStep.None && drop.MacName is null);
        PairText.Text = drop.Step switch
        {
            PairingStep.Compare => "Does your Mac show this same code? If it does not, press Cancel.",
            PairingStep.WaitingForMac => "Now confirm the code on your Mac.",
            _ => "Connecting…",
        };
        var code = drop.Step is PairingStep.Compare or PairingStep.WaitingForMac ? drop.Code ?? "" : "";
        PairCode.Text = code;
        PairCode.Visibility = If(code.Length > 0);
        PairConfirm.Visibility = If(drop.Step == PairingStep.Compare);
        PairProblem.Text = drop.PairingProblem;
        PairProblem.Visibility = If(drop.PairingProblem is not null);
        ControlPanel.Visibility = PairedPanel.Visibility;
        ControlBox.IsChecked = drop.MacMayControl;
        ShareBox.IsChecked = drop.ShareClipboard;
        ShareState.Text = !drop.ShareClipboard || !drop.Connected || drop.MacSharesClipboard ? "" : $"{drop.MacName} does not share its clipboard yet. It needs a newer Xotch with this switched on.";
        ShareState.Visibility = If(ShareState.Text.Length > 0);
        PairedName.Text = drop.MacName;
        PairedState.Text = drop.Connected ? "Connected" : drop.MacForgot ? "This PC was removed on the Mac. Press Remove, then connect them again." : "Not connected. Is the Mac awake, on this network, and running Xotch?";

        MacList.Children.Clear();
        foreach (var mac in drop.Macs)
        {
            var button = new Button { Style = (Style)FindResource("Chip"), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0A, 0x84, 0xFF)), Content = $"Connect to {mac.Name}", Margin = new(0, 0, 6, 6) };
            button.Click += (_, _) => drop.Pair(mac.Addresses[0], mac.Port);
            MacList.Children.Add(button);
        }
    }

    private static void OpenSite(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // no browser to open it with
    }

    internal void ShowUpdates() => UpdatesTab.IsChecked = true;

    private async void PressUpdate()
    {
        switch (_app.Updates.Status)
        {
            case UpdateStatus.Ready: _app.Updates.Install(); break;
            case UpdateStatus.Off: OpenSite("https://pranava77.github.io/WinNotch/"); break;
            default: await _app.Updates.Check(); break;
        }
    }

    private void ShowUpdate()
    {
        var u = _app.Updates;
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        const string blue = "#0A84FF", green = "#30D158", orange = "#FF9F0A", grey = "#A6A6AE";
        var (icon, colour, title, detail, button) = u.Status switch
        {
            UpdateStatus.Idle => ("Repeat", grey, $"WinNotch {version}", "Not checked yet.", "Check now"),
            UpdateStatus.UpToDate => ("Done", green, "WinNotch is up to date", $"Version {version}. Checked {When(u.LastChecked)}.", "Check now"),
            UpdateStatus.Checking => ("Repeat", blue, "Looking for a new version…", $"You have version {version}.", null),
            UpdateStatus.Downloading => ("Down", blue, $"Downloading WinNotch {u.NewVersion}", "", null),
            UpdateStatus.Ready => ("Down", blue, $"WinNotch {u.NewVersion} is ready", _app.Settings.AutoUpdate ? "It also installs while you are away." : "Restart WinNotch to install it. It takes a few seconds.", "Restart and update"),
            UpdateStatus.Failed => ("Warning", orange, "The update did not work", u.Problem, "Try again"),
            _ => ("Warning", grey, "This copy does not update itself", $"Version {version}. Install WinNotch with the setup file to get updates.", "Get the setup file"),
        };
        UpdateIcon.Data = (System.Windows.Media.Geometry)FindResource(icon);
        UpdateTint.Color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(colour);
        UpdateIcon.Stroke = new System.Windows.Media.SolidColorBrush(UpdateTint.Color);
        UpdateTitle.Text = title;
        UpdateDetail.Text = detail;
        var downloading = u.Status == UpdateStatus.Downloading;
        UpdateDetail.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
        UpdateProgress.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateBar.Value = u.Progress;
        UpdatePercent.Text = $"{Math.Floor(u.Progress * 100)}%";
        UpdateButton.Content = button;
        UpdateButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateButton.Background = new System.Windows.Media.SolidColorBrush(u.Status == UpdateStatus.Ready ? UpdateTint.Color : System.Windows.Media.Color.FromRgb(0x3A, 0x3A, 0x42));
        UpdateChoices.Visibility = u.Status == UpdateStatus.Off ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string When(DateTime? time) => time is not { } t ? "just now" : t.Date == DateTime.Today ? $"today at {t:t}" : $"{t:d MMMM} at {t:t}";

    private void Bind(CheckBox box, bool value, Action<bool> set)
    {
        box.IsChecked = value;
        // Not Click, which screen readers do not raise on a switch.
        box.Checked += (_, _) => { set(true); Apply(); };
        box.Unchecked += (_, _) => { set(false); Apply(); };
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
