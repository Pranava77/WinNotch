using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Core.Drop;
using WinNotch.Services;

namespace WinNotch.Views;

public partial class ShelfView : UserControl
{
    private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), Grey = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x5E));
    private readonly Shelf _shelf;
    private readonly DropService _drop;
    private readonly PhoneService _phone;
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private string? _message;
    private Point? _pressed;

    /// <summary>True while files are being dragged out, so the notch stays open.</summary>
    internal bool DraggingOut { get; private set; }
    internal event Action? DragFinished;

    internal ShelfView(Shelf shelf, DropService drop, PhoneService phone)
    {
        InitializeComponent();
        (_shelf, _drop, _phone) = (shelf, drop, phone);
        shelf.Changed += Refresh;
        Ring.Stroke = Blue;
        drop.Changed += () => { ShowMac(); ShowTransfer(); };
        drop.Progressed += ShowTransfer;
        phone.Changed += ShowPhone;
        phone.Progressed += () => { ShowPhone(); ShowTransfer(); };
        PhoneStart.Click += (_, _) => phone.Start();
        PhoneStart2.Click += (_, _) => phone.Start();
        PhoneStop.Click += (_, _) => { if (phone.Current is null) phone.Stop(); else phone.Cancel(); };
        void OnEnded(Transfer t)
        {
            _message = t.State == TransferState.Failed ? t.Problem : t.State == TransferState.Cancelled ? "Cancelled" : t.Incoming ? $"{t.Label} is in Downloads" : $"Sent {t.Label}";
            _messageTimer.Stop();
            _messageTimer.Start();
            ShowTransfer();
        }
        drop.Ended += OnEnded;
        phone.Ended += OnEnded;
        _messageTimer.Tick += (_, _) => { _messageTimer.Stop(); _message = null; ShowTransfer(); ShowPhone(); };
        SendAll.Click += (_, _) => drop.Send([.. shelf.Paths]);
        CancelTransfer.Click += (_, _) => { if (drop.Current is null) phone.Cancel(); else drop.Cancel(); };
        ClearAll.Click += (_, _) => shelf.Clear();
        MakeDraggable(DragAll, () => [.. shelf.Paths]);
        Scroll.PreviewMouseWheel += (_, e) => { Scroll.ScrollToHorizontalOffset(Scroll.HorizontalOffset - e.Delta); e.Handled = true; };
        Refresh();
    }

    private void Refresh()
    {
        var n = _shelf.Paths.Count;
        Empty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        Scroll.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowMac();
        ShowTransfer();
        Tiles.Children.Clear();
        foreach (var path in _shelf.Paths) Tiles.Children.Add(Tile(path));
    }

    private void ShowMac()
    {
        SendAll.IsEnabled = _drop.Connected;
        SendAll.Content = new TextBlock { Text = _drop.Connected ? $"Send to {_drop.MacName}" : $"{_drop.MacName} is not connected" };
    }

    private string? _shownAddress;

    private void ShowPhone()
    {
        var on = _phone.Address is not null || _phone.Problem is not null;
        PhonePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        PhoneCodeBox.Visibility = _phone.Address is null ? Visibility.Collapsed : Visibility.Visible;
        if (_phone.Address != _shownAddress)
        {
            _shownAddress = _phone.Address;
            PhoneCode.Data = _shownAddress is null ? null : Geometry.Parse(Net.Codecrete.QrCodeGenerator.QrCode.EncodeText(_shownAddress, Net.Codecrete.QrCodeGenerator.QrCode.Ecc.Low).ToGraphicsPath());
        }
        AutomationProperties.SetItemStatus(PhoneText, _phone.Address ?? "");   // for the test, which has no camera
        var t = _phone.Current;
        PhoneStop.Content = t is null ? "Done" : "Cancel";
        (PhoneTitle.Text, PhoneText.Text) = _phone switch
        {
            { Problem: { } problem } => ("The phone can't reach this PC", problem),
            _ when t is not null => ($"Receiving {t.Label}", $"{Format.Bytes(t.Done)} of {Format.Bytes(t.Total)}"),
            { Seen: true } => ("Your phone is connected", _message ?? "Pick photos or files on it. They arrive in Downloads and on this shelf."),
            { Slow: true } => ("No phone yet", "Both have to be on the same Wi-Fi. If Windows asked about its firewall, WinNotch needs Allow."),
            _ => ("Scan this with your phone's camera", "It opens a page where you pick photos or files. Nothing to install. Use the same Wi-Fi as this PC."),
        };
    }

    private void ShowTransfer()
    {
        var (n, t) = (_shelf.Paths.Count, _drop.Current ?? _phone.Current);
        Count.Text = _message ?? (n >= Shelf.Capacity ? $"{n} files, the shelf is full" : n == 1 ? "1 file" : $"{n} files");
        // With an empty shelf the bar has nothing to offer, but it still tells how the last transfer went.
        FilesBar.Visibility = t is null && (n > 0 || _message is not null) ? Visibility.Visible : Visibility.Collapsed;
        DragAll.Visibility = ClearAll.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        SendAll.Visibility = n > 0 && _drop.MacName is not null ? Visibility.Visible : Visibility.Collapsed;
        TransferBar.Visibility = t is null ? Visibility.Collapsed : Visibility.Visible;
        if (t is null) return;
        Ring.Value = t.Fraction;
        TransferText.Text = $"{(t.Incoming ? "Receiving" : "Sending")} {t.Label}, {Format.Bytes(t.Done)} of {Format.Bytes(t.Total)}";
    }

    // ---- Dropping files in ----

    /// <summary>With a paired Mac, offers two places to drop: the shelf on the left and the Mac on the right.</summary>
    internal void ShowDropChoice(DragEventArgs e)
    {
        if (_drop.MacName is null) return;
        DropChoice.Visibility = Visibility.Visible;
        MacText.Text = _drop.Connected ? $"Send to {_drop.MacName}" : $"{_drop.MacName} is not connected";
        MacChoice.Opacity = _drop.Connected ? 1 : 0.45;
        var mac = DropsOnMac(e);
        MacBox.Stroke = mac ? Blue : Grey;
        KeepBox.Stroke = mac ? Grey : Blue;
    }

    internal void HideDropChoice() => DropChoice.Visibility = Visibility.Collapsed;

    internal bool DropsOnMac(DragEventArgs e) => _drop.Connected && DropChoice.Visibility == Visibility.Visible && e.GetPosition(this).X > ActualWidth / 2;

    private Button Tile(string path)
    {
        var name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        if (name.Length == 0) name = path;
        var icon = new Image { Width = 36, Height = 36, Source = FileIcons.For(path, folder: false) };
        var remove = new Button
        {
            Style = (Style)FindResource("IconButton"), Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new(0, -4, -4, 0), Visibility = Visibility.Hidden, ToolTip = "Remove from shelf",
            Content = new System.Windows.Shapes.Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Close"), LayoutTransform = new ScaleTransform(0.6, 0.6) },
        };
        AutomationProperties.SetName(remove, $"Remove {name}");
        remove.Click += (_, e) => { e.Handled = true; _shelf.Remove(path); };

        var send = new Button
        {
            Style = (Style)FindResource("IconButton"), Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new(-4, -4, 0, 0), Visibility = Visibility.Hidden,
            Content = new System.Windows.Shapes.Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Up"), LayoutTransform = new ScaleTransform(0.6, 0.6) },
        };
        send.Click += (_, e) => { e.Handled = true; _drop.Send([path]); };

        var body = new Grid { Width = 78, Height = 80 };
        body.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { icon, new TextBlock { Text = name, FontSize = 11, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 0) } },
        });
        body.Children.Add(remove);
        body.Children.Add(send);
        var tile = new Button
        {
            Style = (Style)FindResource("Chip"), Height = double.NaN, Padding = new(6, 4, 6, 4), Margin = new(0, 0, 8, 0),
            Content = body, ToolTip = path,
        };
        AutomationProperties.SetName(tile, name);
        tile.MouseEnter += (_, _) =>
        {
            remove.Visibility = Visibility.Visible;
            if (!_drop.Connected) return;
            send.Visibility = Visibility.Visible;
            send.ToolTip = $"Send to {_drop.MacName}";
            AutomationProperties.SetName(send, $"Send {name} to {_drop.MacName}");
        };
        tile.MouseLeave += (_, _) => remove.Visibility = send.Visibility = Visibility.Hidden;
        tile.MouseDoubleClick += (_, _) => Open(path);
        tile.KeyDown += (_, e) => { if (e.Key == Key.Delete) _shelf.Remove(path); else if (e.Key == Key.Enter) Open(path); };
        MakeDraggable(tile, () => [path]);
        LookUp(path, icon, tile);
        return tile;
    }

    // Disk access happens off the UI thread because the file may be on a slow or missing drive.
    private static async void LookUp(string path, Image icon, UIElement tile)
    {
        try
        {
            var (folder, exists) = await Task.Run(() => (Directory.Exists(path), System.IO.Path.Exists(path)));
            if (folder) icon.Source = FileIcons.For(path, folder: true);
            tile.Opacity = exists ? 1 : 0.4;
        }
        catch (Exception e) { Log.Error("Looking up a shelf file", e); }
    }

    private static void Open(string path) => Task.Run(() =>
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Error("Opening a shelf file", e); }
    });

    private void MakeDraggable(UIElement source, Func<string[]> paths)
    {
        source.PreviewMouseLeftButtonDown += (_, e) => _pressed = e.GetPosition(this);
        source.PreviewMouseLeftButtonUp += (_, _) => _pressed = null;
        source.PreviewMouseMove += (_, e) =>
        {
            if (_pressed is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - from;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _pressed = null;
            var files = paths();
            if (files.Length == 0) return;
            DraggingOut = true;
            // Copy and link only: moving would take the original away from its folder.
            try { DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy | DragDropEffects.Link); }
            catch (Exception x) { Log.Error("Dragging files out", x); }
            finally { DraggingOut = false; DragFinished?.Invoke(); }
        };
    }
}
