using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Core.Drop;
using WinNotch.Interop;
using WinNotch.Services;
using WinNotch.Views;

namespace WinNotch;

public partial class NotchWindow : Window
{
    private const int HotkeyId = 1, MicrophoneHotkeyId = 2;
    private const double WindowWidth = 800, WindowHeight = 250;
    private readonly AppServices _app;
    private readonly HomeView _home;
    private readonly SoundView _soundView;
    private readonly AppsView _appsView;
    private readonly TimerView _timerView;
    private readonly ShelfView _shelfView;
    private readonly ClipboardView _clipView;
    private readonly MessagesView _messagesView;
    private readonly DispatcherTimer _messageTimer = new();
    private readonly List<Message> _messages = [];   // the first one shows
    private readonly DispatcherTimer _clock = new(), _hud = new() { Interval = TimeSpan.FromSeconds(1.6) },
        _hover = new(), _countdownTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CoverWatcher _cover = new();
    private readonly List<AnimationClock> _beats = [];
    private TrayIcon? _tray;
    private PowerService? _power;
    private IntPtr _hwnd;
    private NotchView _view = new(NotchKind.Hidden, false);
    private readonly Dictionary<NotchKind, (FrameworkElement Page, Thickness Margin)> _pages;
    private NotchSize _size;
    private bool _expanded, _noticeShowing, _openedByKeyboard, _hotkeyOn, _microphoneHotkeyOn, _visualizerOn, _draggingIn;

    internal event Action? SettingsRequested, UpdatesRequested, QuitRequested, AddFavouriteRequested;
    internal event Action<int, IntPtr>? WindowMessage;

    internal NotchWindow(AppServices app)
    {
        InitializeComponent();
        _app = app;
        (Width, Height) = (WindowWidth, WindowHeight);
        Tag = "pointer";   // see the Focus style
        _home = new(app.Media, app.Volume, app.Brightness, app.Microphone, app.Awake);
        _soundView = new(app.Sound);
        _appsView = new(app.Favourites);
        _timerView = new(app.Timer, app.Focus);
        _shelfView = new(app.Shelf, app.Drop, app.Phone);
        _clipView = new(app.Clipboard, () => app.Settings.ClipboardHistory);
        _messagesView = new(app.Notifications);
        Surface.ClipTarget = Pages;
        TransferRing.Stroke = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
        SatelliteRing.Stroke = (Brush)FindResource("Accent");
        BuildBars();
        _pages = PagesByKind().ToDictionary(p => p.Key, p => (p.Value, p.Value.Margin));
        foreach (var (page, _) in _pages.Values)
        {
            page.HorizontalAlignment = HorizontalAlignment.Center;
            page.VerticalAlignment = VerticalAlignment.Top;
            page.Visibility = Visibility.Collapsed;
            page.Opacity = 0;
        }

        HomeTab.Checked += (_, _) => TabHost.Content = _home;
        SoundTab.Checked += (_, _) => TabHost.Content = _soundView;
        AppsTab.Checked += (_, _) => TabHost.Content = _appsView;
        TimerTab.Checked += (_, _) => TabHost.Content = _timerView;
        ShelfTab.Checked += (_, _) => TabHost.Content = _shelfView;
        ClipTab.Checked += (_, _) => TabHost.Content = _clipView;
        MessagesTab.Checked += (_, _) => TabHost.Content = _messagesView;
        HomeTab.IsChecked = true;
        UpdateButton.Click += (_, _) => { Collapse(); UpdatesRequested?.Invoke(); };
        SettingsButton.Click += (_, _) => { Collapse(); SettingsRequested?.Invoke(); };
        _appsView.AddRequested += () => { Collapse(); AddFavouriteRequested?.Invoke(); };
        _appsView.Opened += Collapse;
        _appsView.Failed += f => ShowNotice("Apps", Brushes.White, f.Name, "Could not open");
        AlertDismiss.Click += (_, _) => { if (app.Focus.On) app.Focus.PrepareNextRound(); else app.Timer.Reset(); };
        AlertRepeat.Click += (_, _) => { if (app.Focus.On) app.Focus.StartNextRound(); else app.Timer.Start(); };
        _timerView.FocusChosen += () =>
        {
            (app.Settings.Focus, app.Settings.FocusMinutes) = (app.Focus.On, app.Focus.Plan.Work);
            app.SaveSettings();
        };
        app.Focus.BreakStarted += () => ShowNotice("Cup", TimerView.BreakGreen, app.Focus.Phase == FocusPhase.LongBreak ? "Time for a long break" : "Time for a break", $"{app.Focus.Minutes} min");
        _messagesView.Opened += Collapse;
        _messagesView.CodeWanted += CopyCode;
        MessageClose.Click += (_, _) => NextMessage();
        MessageAction.Click += (_, _) => { if (_messages is [{ Action: { } a }, ..]) a.Do(); };
        MessageSecond.Click += (_, _) => { if (_messages is [{ Second: { } a }, ..]) a.Do(); };
        // While the pointer is on it, someone is reading it.
        _messageTimer.Tick += (_, _) => { if (MessagePage.IsMouseOver) _messageTimer.Interval = TimeSpan.FromSeconds(1.5); else NextMessage(); };

        app.Media.Changed += OnMedia;
        app.Timer.Changed += OnTimer;
        app.Timer.Finished += OnTimerFinished;
        app.Volume.ChangedOutside += () => { if (app.Settings.VolumePopup) ShowHud(app.Volume.Muted ? "Muted" : "Speaker", app.Volume.Muted ? 0 : app.Volume.Level); };
        app.Brightness.ChangedOutside += () => { if (app.Settings.BrightnessPopup) ShowHud("Sun", app.Brightness.Level); };
        app.Volume.HeadphonesConnected += name => { if (app.Settings.HeadphoneAlerts) ShowNotice("Headphones", Brushes.White, name, "Connected"); };
        app.Microphone.Changed += OnCapture;
        app.Microphone.Switched += () => ShowNotice(app.Microphone.Muted ? "MicOff" : "Mic", app.Microphone.Muted ? MutedRed : Brushes.White, "Microphone", app.Microphone.Muted ? "Muted" : "On");
        app.Weather.Changed += ShowWeather;
        app.Capture.Changed += OnCapture;
        app.Lyrics.Changed += OnLyrics;
        app.Drop.Progressed += OnTransfer;
        app.Drop.Ended += OnTransferEnded;
        app.Phone.Progressed += OnTransfer;
        app.Phone.Ended += OnTransferEnded;
        app.Phone.Changed += () => { if (_expanded) Hover(Root.IsMouseOver); };
        app.Downloads.Progressed += OnDownload;
        app.Downloads.All.Started += d => ShowNotice("Down", TransferRing.Stroke, d.Name ?? "Download", "Started");
        app.Downloads.All.Finished += OnDownloaded;
        app.Notifications.Arrived += OnNotification;
        app.Notifications.Changed += ShowMessagesTab;
        app.Drop.SharingChanged += EnableClipboard;
        app.Drop.Copied += app.Clipboard.Receive;
        app.Clipboard.TextCopied += app.Drop.SendClip;
        app.Control.Changed += OnControl;
        _cover.Changed += Refresh;
        _cover.ForegroundChanged += KeepOnTop;
        _countdownTick.Tick += (_, _) => app.Timer.Tick();
        _hud.Tick += (_, _) => { _hud.Stop(); _noticeShowing = false; Refresh(); };
        _clock.Tick += (_, _) => ShowClock();
        _hover.Tick += (_, _) => { _hover.Stop(); OnHoverSettled(); };

        Root.MouseEnter += (_, _) => Hover(true);
        Root.MouseLeave += (_, _) => Hover(false);
        Root.PreviewMouseUp += (_, _) => { if (!Root.IsMouseOver) Hover(false); };
        // The mascot is in the pill, so leave time to click it before the notch opens. A click is for the mascot alone.
        PillMascot.MouseEnter += (_, _) => Hover(true);
        PillMascot.MouseLeave += (_, _) => { if (Root.IsMouseOver) Hover(true); };
        PillMascot.MouseLeftButtonDown += (_, e) => { _hover.Stop(); PillMascot.Boop(); e.Handled = true; };
        PillMascot.MouseLeftButtonUp += (_, e) => e.Handled = true;
        MouseLeftButtonUp += (_, _) => { if (_view.Kind == NotchKind.Message) OpenMessage(); else if (!_expanded && _view.Kind != NotchKind.Alert) Expand(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _expanded) { Collapse(); e.Handled = true; } };
        Deactivated += (_, _) => { if (_openedByKeyboard) Collapse(); };
        _shelfView.DragFinished += () => Hover(Root.IsMouseOver);
        DragEnter += OnDragIn;
        DragOver += OnDragIn;
        DragLeave += (_, _) => { _draggingIn = false; _shelfView.HideDropChoice(); Hover(false); };
        Drop += OnDrop;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
    }

    private Dictionary<NotchKind, FrameworkElement> PagesByKind() => new()
    {
        [NotchKind.Idle] = IdlePage, [NotchKind.Media] = MediaPage, [NotchKind.Lyrics] = LyricsPage, [NotchKind.Notice] = NoticePage, [NotchKind.Transfer] = TransferPage, [NotchKind.Download] = DownloadPage, [NotchKind.Message] = MessagePage, [NotchKind.Timer] = TimerPage,
        [NotchKind.Hud] = HudPage, [NotchKind.Alert] = AlertPage, [NotchKind.Expanded] = ExpandedPage,
    };

    // ---- Window ----

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Stay out of Alt+Tab and never take the keyboard from the program in use.
        SetActivatable(false);
        HwndSource.FromHwnd(_hwnd)!.AddHook(OnWindowMessage);
        _tray = new TrayIcon(_hwnd);
        _tray.Open += OpenFromKeyboard;
        _tray.Settings += () => SettingsRequested?.Invoke();
        _tray.Quit += () => QuitRequested?.Invoke();
        _tray.Update += _app.Updates.Install;
        _tray.CheckForUpdates += () => { UpdatesRequested?.Invoke(); _ = _app.Updates.Check(); };
        _app.Updates.Changed += OnUpdate;
        WindowMessage += _tray.OnMessage;
        _power = new PowerService(_hwnd);
        _power.Alert += OnPower;
        ApplySettings();
        ShowClock();
        _cover.Check();
    }

    private void SetActivatable(bool on)
    {
        var style = Native.GetWindowLongPtrW(_hwnd, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW;
        style = on ? style & ~Native.WS_EX_NOACTIVATE : style | Native.WS_EX_NOACTIVATE;
        Native.SetWindowLongPtrW(_hwnd, Native.GWL_EXSTYLE, new(style));
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_HOTKEY when (int)wParam == HotkeyId: if (_expanded) Collapse(); else OpenFromKeyboard(); break;
            case Native.WM_HOTKEY when (int)wParam == MicrophoneHotkeyId: _app.Microphone.Toggle(); break;
            case Native.WM_CLIPBOARDUPDATE: _app.Clipboard.OnClipboardUpdate(); break;
            case Native.WM_DISPLAYCHANGE:
                Dispatcher.BeginInvoke(() => { Place(); _app.Brightness.Refresh(_app.Settings.Display); });
                break;
            case Native.WM_SETTINGCHANGE: Dispatcher.BeginInvoke(Place); break;   // the work area may have moved
        }
        WindowMessage?.Invoke(msg, lParam);
        _power?.OnMessage(msg, wParam);
        return IntPtr.Zero;
    }

    /// <summary>Centres the window at the top of the chosen display, in physical pixels.</summary>
    private void Place()
    {
        if (DisplayInfo.Find(_app.Settings.Display) is not { } d) return;
        // Fixed sizes: Width and Height are briefly wrong while moving between displays with different scaling.
        int w = (int)Math.Ceiling(WindowWidth * d.Scale), h = (int)Math.Ceiling(WindowHeight * d.Scale);
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, d.Monitor.Left + (d.Monitor.Width - w) / 2, d.Work.Top, w, h, Native.SWP_NOACTIVATE);
    }

    private void KeepOnTop() => Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    internal void ApplySettings()
    {
        var s = _app.Settings;
        Surface.Floating = s.Style == NotchStyle.Island;
        Pages.Margin = new(0);
        var character = Mascot.Known(s.Mascot);
        PillMascot.Character = character;
        _home.ShowMascot(s.MascotOnHome ? character : null);
        foreach (var (kind, (page, margin)) in _pages)
        {
            var size = SizeOf(kind);
            var room = s.MascotInPill && Presentation.HasMascot(kind) && !MascotAlone(kind) ? Presentation.MascotRoom : 0;
            page.Margin = new(margin.Left + room, margin.Top, margin.Right, margin.Bottom);
            page.Width = size.Width - page.Margin.Left - page.Margin.Right;
            page.Height = size.Height - page.Margin.Top - page.Margin.Bottom;
            page.RenderTransform = Surface.Floating ? new TranslateTransform(0, NotchSurface.FloatingGap) : Transform.Identity;
        }
        SatelliteMove.Y = Surface.Floating ? NotchSurface.FloatingGap : 3;
        Surface.InvalidateVisual();
        EnableClipboard();
        _app.Downloads.Update();
        _app.Notifications.Update();
        ShowMessagesTab();
        if (s.Hotkey != _hotkeyOn)
        {
            // Control and Alt and N, without repeating while held.
            if (s.Hotkey) _hotkeyOn = Native.RegisterHotKey(_hwnd, HotkeyId, 0x4000 | 0x1 | 0x2, 'N');
            else { Native.UnregisterHotKey(_hwnd, HotkeyId); _hotkeyOn = false; }
        }
        if (s.MicrophoneHotkey != _microphoneHotkeyOn)
        {
            // Control, Alt, Shift and M. Without Shift it would take a key from Word and from some keyboards.
            if (s.MicrophoneHotkey) _microphoneHotkeyOn = Native.RegisterHotKey(_hwnd, MicrophoneHotkeyId, 0x4000 | 0x1 | 0x2 | 0x4, 'M');
            else { Native.UnregisterHotKey(_hwnd, MicrophoneHotkeyId); _microphoneHotkeyOn = false; }
        }
        _cover.Display = s.Display;
        Place();
        _cover.Check();
        ShowClock();
        _app.Lyrics.Update();
        _app.Weather.Update();
        OnMedia();
        OnCapture();
        Refresh();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cover.Dispose();
        _tray?.Dispose();
        _power?.Dispose();
        if (_microphoneHotkeyOn) Native.UnregisterHotKey(_hwnd, MicrophoneHotkeyId);
        if (_hotkeyOn) Native.UnregisterHotKey(_hwnd, HotkeyId);
        _app.Clipboard.Enable(_hwnd, keep: false, share: false);
        base.OnClosed(e);
    }

    // ---- Choosing and showing a state ----

    /// <summary>Nothing to show but the mascot, so it sits in the middle.</summary>
    private bool MascotAlone(NotchKind kind) => kind == NotchKind.Idle && !_app.Settings.ShowClock;

    private NotchSize SizeOf(NotchKind kind) => Presentation.SizeOf(kind, _app.Settings.MascotInPill && !MascotAlone(kind), _app.Settings.MascotOnHome);

    private void Refresh()
    {
        var s = _app.Settings;
        var next = Presentation.Choose(new(
            Fullscreen: s.HideInFullscreen && _cover.Cover == Cover.Fullscreen,
            Expanded: _expanded,
            HudActive: _hud.IsEnabled && !_noticeShowing,
            NoticeActive: _hud.IsEnabled && _noticeShowing,
            LyricLine: _app.Lyrics.Line.Length > 0,
            CaptureInUse: ShowsCapture,
            TimerFinished: _app.Timer.State == CountdownState.Finished,
            TransferActive: CurrentTransfer is not null,
            MessageActive: _messages.Count > 0,
            DownloadActive: _app.Downloads.All.Current is not null,
            TimerActive: _app.Timer.IsActive,
            MediaPlaying: _app.Media.Current?.Playing == true,
            OverMaximized: s.ShrinkOverMaximized && _cover.Cover == Cover.Maximized));
        var size = SizeOf(next.Kind);
        var mascot = s.MascotInPill && Presentation.HasMascot(next.Kind);
        if (next == _view && size == _size && mascot == PillMascot.IsHitTestVisible) return;

        var previous = _view;
        (_view, _size) = (next, size);
        var animate = SystemParameters.ClientAreaAnimation;
        if (next.Kind == NotchKind.Hidden)
        {
            // Gone completely, so a full-screen game or film is not drawn underneath a transparent window.
            _expanded = false;
            Visibility = Visibility.Hidden;
        }
        else if (previous.Kind == NotchKind.Hidden) { Visibility = Visibility.Visible; KeepOnTop(); }

        if (mascot) MoveMascot(animate && PillMascot.Visibility == Visibility.Visible);
        Surface.AnimateTo(size, animate && next.Kind != NotchKind.Hidden);
        foreach (var (kind, (page, _)) in _pages) Fade(page, kind == next.Kind, animate);
        Fade(PillMascot, mascot, animate);
        MoveSatellite(next, animate);
        PlaceDots();
        UpdateVisualizer();
        UpdateClockTimer();
    }

    private static void Fade(FrameworkElement page, bool show, bool animate)
    {
        page.IsHitTestVisible = show;
        if (show) page.Visibility = Visibility.Visible;
        else if (page.Visibility != Visibility.Visible) return;
        if (!animate)
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = show ? 1 : 0;
            if (!show) page.Visibility = Visibility.Collapsed;
            return;
        }
        var fade = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 200 : 90)) { BeginTime = TimeSpan.FromMilliseconds(show ? 70 : 0) };
        if (!show) fade.Completed += (_, _) => { if (!page.IsHitTestVisible) page.Visibility = Visibility.Collapsed; };
        page.BeginAnimation(OpacityProperty, fade);
    }

    private void MoveMascot(bool animate)
    {
        var (time, ease) = Surface.MotionTo(_size, animate);
        var x = MascotAlone(_view.Kind) ? 0 : PillMascot.Width / 2 + 1 - _size.Width / 2;
        var y = (Surface.Floating ? NotchSurface.FloatingGap : 0) + _size.Height / 2 - PillMascot.Height * MascotView.VisualCentre;
        MascotMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, time) { EasingFunction = ease });
        MascotMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, time) { EasingFunction = ease });
    }

    private void MoveSatellite(NotchView view, bool animate)
    {
        var x = view.Satellite ? _size.Width / 2 + 17 + 14 : 0;
        var time = TimeSpan.FromMilliseconds(animate ? 420 : 0);
        SatelliteMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, time) { EasingFunction = new SpringEase(0.78) });
        Satellite.BeginAnimation(OpacityProperty, new DoubleAnimation(view.Satellite ? 1 : 0, TimeSpan.FromMilliseconds(animate ? 160 : 0)));
        Satellite.IsHitTestVisible = view.Satellite;
    }

    // ---- Opening and closing ----

    private bool Busy => Mouse.LeftButton == MouseButtonState.Pressed || _shelfView.DraggingOut || _draggingIn || _app.Phone.Waiting && _shelfView.IsVisible;

    private void Hover(bool inside)
    {
        _hover.Stop();
        if (inside == _expanded || (inside && !_app.Settings.ExpandOnHover)) return;
        // A short wait avoids opening when the pointer only passes over, and closing on a small slip.
        _hover.Interval = TimeSpan.FromMilliseconds(!inside ? 380 : PillMascot.IsMouseOver ? 700 : 130);
        _hover.Start();
    }

    private void OnHoverSettled()
    {
        var inside = Root.IsMouseOver;
        if (inside && !_expanded && _view.Kind is not (NotchKind.Alert or NotchKind.Message)) Expand();
        else if (!inside && _expanded && !_openedByKeyboard && !Busy) Collapse();
    }

    private void Expand()
    {
        if (_expanded) return;
        _expanded = true;
        _app.Weather.Update();
        Refresh();
    }

    private void Collapse()
    {
        _hover.Stop();
        if (!_expanded) return;
        _expanded = false;
        if (_openedByKeyboard) { _openedByKeyboard = false; Tag = "pointer"; SetActivatable(false); }
        Refresh();
    }

    /// <summary>Opens with keyboard focus, so Tab, arrows and Escape work. Used by the hotkey and the tray icon.</summary>
    internal void OpenFromKeyboard()
    {
        if (_view.Kind == NotchKind.Hidden) return;
        Expand();
        SetActivatable(true);
        Native.SetForegroundWindow(_hwnd);
        Activate();
        _openedByKeyboard = true;
        Tag = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            new[] { HomeTab, SoundTab, AppsTab, TimerTab, ShelfTab, ClipTab, MessagesTab }.First(t => t.IsChecked == true).Focus());
    }

    private void OnDragIn(object sender, DragEventArgs e)
    {
        var files = e.Data.GetDataPresent(DataFormats.FileDrop) && !_shelfView.DraggingOut;
        e.Effects = files ? e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy) : DragDropEffects.None;
        e.Handled = true;
        if (!files) return;
        _draggingIn = true;
        _hover.Stop();
        ShelfTab.IsChecked = true;
        _shelfView.ShowDropChoice(e);
        Expand();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        _draggingIn = false;
        if (!_shelfView.DraggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            if (_shelfView.DropsOnMac(e)) _app.Drop.Send(files); else _app.Shelf.Add(files);
        }
        _shelfView.HideDropChoice();
        e.Handled = true;
        Hover(Root.IsMouseOver);
    }

    // ---- Live content ----

    private void ShowClock()
    {
        ClockText.Text = _app.Settings.ShowClock ? DateTime.Now.ToString("t") : "";
        BigClock.Text = DateTime.Now.ToString("t");
        UpdateClockTimer();
    }

    private void ShowWeather()
    {
        WeatherPanel.Visibility = _app.Weather.Now is null ? Visibility.Collapsed : Visibility.Visible;
        if (_app.Weather.Now is not { } w) return;
        WeatherIcon.Data = (Geometry)FindResource(w.Icon);
        WeatherText.Text = w.Degrees;
        WeatherPanel.ToolTip = $"{w.Text} in {_app.Settings.WeatherPlace?.Name}" + (w.Rain is { } rain ? $"\n{rain}% chance of rain or snow today" : "") + "\nWeather data by Open-Meteo.com";
        System.Windows.Automation.AutomationProperties.SetName(WeatherText, $"{w.Degrees} {w.Text}");
    }

    private void UpdateClockTimer()
    {
        _clock.Stop();
        if (_view.Kind != NotchKind.Expanded && (_view.Kind != NotchKind.Idle || !_app.Settings.ShowClock)) return;
        var now = DateTime.Now;
        // Wake once, just after the next minute starts. Catch up first if the text went stale while hidden.
        if (BigClock.Text != now.ToString("t")) { ClockText.Text = _app.Settings.ShowClock ? now.ToString("t") : ""; BigClock.Text = now.ToString("t"); }
        _clock.Interval = TimeSpan.FromMilliseconds(60_050 - now.Second * 1000 - now.Millisecond);
        _clock.Start();
    }

    private void OnMedia()
    {
        if (_app.Media.Current is { } m)
        {
            MiniTitle.Text = m.Title;
            MiniArt.ImageSource = LyricsArt.ImageSource = m.Art;
        }
        Refresh();
        UpdateVisualizer();
    }

    private void OnTimer()
    {
        var t = _app.Timer;
        TimerText.Text = Format.Remaining(t.Remaining);
        TimerText.Foreground = SatelliteRing.Stroke = _app.Focus is { On: true, Phase: not FocusPhase.Work } ? TimerView.BreakGreen : (Brush)FindResource("Accent");
        SatelliteRing.InvalidateVisual();
        TimerText.Opacity = t.State == CountdownState.Paused ? 0.55 : 1;
        TimerMarks.Show(t.Fraction);
        SatelliteRing.Value = t.Fraction;
        // In rounds only a break ends with an alarm. Work runs on into the next break.
        AlertTitle.Text = _app.Focus.On ? "The break is over" : "Time's up";
        AlertText.Text = _app.Focus.On ? $"Ready for round {_app.Focus.NextRound}?" : $"{Format.Remaining(t.Duration)} timer finished";
        AlertRepeat.ToolTip = _app.Focus.On ? $"Start round {_app.Focus.NextRound}" : "Start again";
        if (t.State == CountdownState.Running) _countdownTick.Start(); else _countdownTick.Stop();
        Refresh();
    }

    private void OnTimerFinished()
    {
        if (_app.Settings.TimerSound) System.Media.SystemSounds.Exclamation.Play();
    }

    private void ShowHud(string icon, double level)
    {
        if (_expanded) return;   // the sliders already show it
        _noticeShowing = false;
        _hud.Interval = TimeSpan.FromSeconds(1.6);
        HudIcon.Data = (Geometry)FindResource(icon);
        HudBar.Show(level);
        HudText.Text = $"{Math.Round(level * 100)}%";
        _hud.Stop();
        _hud.Start();
        Refresh();
    }

    private void ShowNotice(string icon, Brush colour, string text, string value)
    {
        if (_expanded) return;
        NoticeIcon.Data = (Geometry)FindResource(icon);
        NoticeIcon.Stroke = colour;
        NoticeText.Text = text;
        NoticeValue.Text = value;
        _noticeShowing = true;
        _hud.Stop();
        _hud.Interval = TimeSpan.FromSeconds(3);
        _hud.Start();
        Refresh();
    }

    private void OnPower(PowerAlert alert, int percent)
    {
        if (!_app.Settings.PowerAlerts) return;
        var (icon, colour, text) = alert switch
        {
            PowerAlert.PluggedIn => ("Bolt", Color.FromRgb(0x30, 0xD1, 0x58), "Charging"),
            PowerAlert.Low => ("Battery", Color.FromRgb(0xFF, 0x9F, 0x0A), "Low battery"),
            _ => ("Battery", Color.FromRgb(0xFF, 0x45, 0x3A), "Battery almost empty"),
        };
        ShowNotice(icon, new SolidColorBrush(colour), text, $"{percent}%");
    }

    // ---- New versions ----

    private void OnUpdate()
    {
        var version = _app.Updates.Status == UpdateStatus.Ready ? _app.Updates.NewVersion : null;
        if (version == _tray!.UpdateVersion) return;   // the progress of a download says nothing new here
        _tray.UpdateVersion = version;
        UpdateButton.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateButton.ToolTip = $"WinNotch {version} is ready to install";
        if (version is not null) ShowNotice("Down", new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), "Update ready", version);
    }

    /// <summary>The first start after an update. It closed and opened by itself, so say why.</summary>
    internal void ShowUpdated(string version) => ShowNotice("Done", new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), "WinNotch updated", version);

    private void OnLyrics()
    {
        if (_app.Lyrics.Line.Length > 0) LyricsText.Text = _app.Lyrics.Line;
        Refresh();
    }

    // ---- Messages: notifications from other apps, and finished downloads ----

    /// <param name="Key">A newer message with the same key takes the place of this one.</param>
    /// <param name="Open">What a click on the message itself does.</param>
    private sealed record Message(string Key, string Title, string From, string Text, double Seconds, Action Open, (string Label, Action Do)? Action = null, (string Label, Action Do)? Second = null, AppNotification? App = null);

    private void Show(Message m)
    {
        if (_expanded) return;   // the person is busy in here, and notifications have their own page
        var at = _messages.FindIndex(x => x.Key == m.Key);
        if (at >= 0) _messages[at] = m; else _messages.Add(m);
        // In a busy chat the newest are worth more than the ones still waiting.
        if (_messages.Count > 3) { _messages.RemoveAt(1); at = -1; }
        if (_messages.Count == 1 || at == 0) ShowFirstMessage();
    }

    private void ShowFirstMessage()
    {
        _messageTimer.Stop();
        if (_messages is [var m, ..])
        {
            (MessageTitle.Text, MessageFrom.Text, MessageText.Text) = (m.Title, m.From.Length > 0 ? "   " + m.From : "", Format.Preview(m.Text));
            MessageText.Visibility = m.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            MessageIcon.Data = (Geometry)FindResource(m.App is null ? "Done" : "Bell");
            MessageIcon.Stroke = m.App is null ? TimerView.BreakGreen : Brushes.White;
            MessageImage.Source = null;
            if (m.App is { } app) ShowMessageIcon(m, app);
            foreach (var (button, action) in new[] { (MessageAction, m.Action), (MessageSecond, m.Second) })
            {
                button.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
                button.Content = action?.Label;
            }
            // Several waiting means less time for each.
            _messageTimer.Interval = TimeSpan.FromSeconds(_messages.Count > 1 && m.Seconds < 8 ? 3 : m.Seconds);
            _messageTimer.Start();
        }
        Refresh();
    }

    private async void ShowMessageIcon(Message m, AppNotification app)
    {
        if (app.AppId.Length == 0) return;
        var icon = await AppLook.Icon(Shell.AppsFolder + app.AppId);
        if (icon is null || _messages is not [var first, ..] || first != m) return;
        (MessageImage.Source, MessageIcon.Data) = (icon, null);
    }

    private void NextMessage()
    {
        if (_messages.Count > 0) _messages.RemoveAt(0);
        ShowFirstMessage();
    }

    private void OpenMessage()
    {
        if (_messages is not [var m, ..]) return;
        NextMessage();
        m.Open();
    }

    private void OnNotification(AppNotification n) => Show(new($"{n.App}\n{n.Title}", n.Title, n.Title == n.App ? "" : n.App, n.Text, n.Code is null ? 5 : 15,
        () => _app.Notifications.Open(n), n.Code is { } code ? ($"Copy {code}", () => { CopyCode(code); ShowCopied(); }) : null, App: n));

    private async void CopyCode(string code) => await _app.Clipboard.Copy(new(ClipKind.Text, code, code, code, code.Length * 2));

    private void ShowCopied()
    {
        MessageAction.Content = "Copied";
        _messageTimer.Interval = TimeSpan.FromSeconds(1.2);
    }

    private void ShowMessagesTab()
    {
        MessagesTab.Visibility = _app.Settings.Notifications ? Visibility.Visible : Visibility.Collapsed;
        if (!_app.Settings.Notifications && MessagesTab.IsChecked == true) HomeTab.IsChecked = true;
    }

    private void OnDownload()
    {
        var all = _app.Downloads.All;
        if (all.Current is { } d)
        {
            DownloadText.Text = all.Count > 1 ? $"{all.Count} downloads" : d.Name ?? "Download";
            DownloadValue.Text = $"{Format.Bytes(all.Bytes)}" + (all.BytesPerSecond > 0 ? $"   {Format.Bytes((long)all.BytesPerSecond)}/s" : "");
        }
        Refresh();
    }

    private void OnDownloaded(string path, long size)
    {
        void Done(Action<string> how) { NextMessage(); how(path); }
        Show(new(path, System.IO.Path.GetFileName(path), "", $"Downloaded, {Format.Bytes(size)}", 8, () => DownloadService.Open(path),
            ("Open", () => Done(DownloadService.Open)), ("Folder", () => Done(DownloadService.ShowInFolder))));
    }

    private void EnableClipboard() => _app.Clipboard.Enable(_hwnd, _app.Settings.ClipboardHistory, _app.Drop.ShareClipboard);

    // ---- Files to and from the Mac and the phone ----

    private Transfer? CurrentTransfer => _app.Drop.Current ?? _app.Phone.Current;

    private void OnTransfer()
    {
        if (CurrentTransfer is { } t)
        {
            TransferIcon.Data = (Geometry)FindResource(t.Incoming ? "Down" : "Up");
            TransferText.Text = t.Label;
            TransferValue.Text = t.State == TransferState.Waiting ? "Waiting" : $"{Math.Floor(t.Fraction * 100)}%";
            TransferRing.Value = t.Fraction;
        }
        Refresh();
    }

    private void OnTransferEnded(Transfer t)
    {
        if (t.State == TransferState.Finished && t.Incoming) _app.Shelf.Add(t.Saved);
        if (t.State == TransferState.Finished) ShowNotice(t.Incoming ? "Down" : "Up", new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), t.Label, t.Incoming ? "Received" : "Sent");
        else if (t.State == TransferState.Failed) ShowNotice(t.Incoming ? "Down" : "Up", new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)), t.Label, t.Incoming ? "Not received" : "Not sent");
    }

    private void OnControl()
    {
        var on = _app.Control.Active;
        ControlDot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PlaceDots();
        if (on) ShowNotice("Laptop", new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), _app.Drop.MacName ?? "Your Mac", "In control");
        else Refresh();
    }

    // ---- Microphone and camera ----

    private static readonly SolidColorBrush MutedRed = new(Color.FromRgb(0xFF, 0x45, 0x3A)), MicrophoneOrange = new(Color.FromRgb(0xFF, 0x9F, 0x0A));

    private bool ShowsCapture => _app.Settings.CaptureDots && _app.Capture.InUse || _app.Control.Active;

    private void OnCapture()
    {
        var c = _app.Capture;
        var on = _app.Settings.CaptureDots;
        MicrophoneDot.Visibility = on && c.Microphone.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MicrophoneDot.Fill = _app.Microphone.Muted ? MutedRed : MicrophoneOrange;   // in use, but nobody hears it
        CameraDot.Visibility = on && c.Camera.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var parts = new List<string>();
        if (c.Camera.Count > 0) parts.Add($"Camera: {string.Join(", ", c.Camera)}");
        if (c.Microphone.Count > 0) parts.Add($"{(_app.Microphone.Muted ? "Mic (muted)" : "Mic")}: {string.Join(", ", c.Microphone)}");
        CaptureText.Text = on ? string.Join("   ", parts) : "";
        CaptureText.ToolTip = CaptureText.Text.Length > 0 ? CaptureText.Text : null;
        PlaceDots();
        Refresh();
    }

    private void PlaceDots()
    {
        // The open notch names the apps instead.
        Dots.Visibility = _view.Kind is NotchKind.Expanded or NotchKind.Hidden or NotchKind.Sliver ? Visibility.Collapsed : Visibility.Visible;
        var size = _size;
        var count = (MicrophoneDot.Visibility == Visibility.Visible ? 1 : 0) + (CameraDot.Visibility == Visibility.Visible ? 1 : 0) + (ControlDot.Visibility == Visibility.Visible ? 1 : 0);
        DotsMove.X = size.Width / 2 - 8;
        DotsMove.Y = (Surface.Floating ? NotchSurface.FloatingGap : 0) + size.Height / 2 - count * 4;
    }

    // ---- Visualizer ----

    private void BuildBars()
    {
        for (var i = 0; i < 4; i++)
            Bars.Children.Add(new Rectangle
            {
                Width = 3, Height = 16, RadiusX = 1.5, RadiusY = 1.5, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new(i * 5.5, 0, 0, 0), RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform(1, 0.3),
            });
    }

    private void UpdateVisualizer()
    {
        var on = _view.Kind == NotchKind.Media && _app.Settings.ShowVisualizer && SystemParameters.ClientAreaAnimation;
        if (on == _visualizerOn) return;
        _visualizerOn = on;
        // Removing an endless animation from its property is not enough: its clock keeps ticking, and keeps the
        // whole window redrawing, until the garbage collector finds it. Stop each clock by hand.
        foreach (var clock in _beats) clock.Controller!.Remove();
        _beats.Clear();
        if (!on) return;
        for (var i = 0; i < Bars.Children.Count; i++)
        {
            var scale = (ScaleTransform)((Rectangle)Bars.Children[i]).RenderTransform;
            var beat = new DoubleAnimation(0.25, i % 2 == 0 ? 0.95 : 0.7, TimeSpan.FromMilliseconds(380 + i * 90)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(beat, 12);   // plenty for four small bars, and far cheaper than 60
            var clock = beat.CreateClock();
            _beats.Add(clock);
            scale.ApplyAnimationClock(ScaleTransform.ScaleYProperty, clock);
        }
    }
}
