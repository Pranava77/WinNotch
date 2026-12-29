using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinNotch.Core;
using WinNotch.Services;

namespace WinNotch.Views;

public partial class ClipboardView : UserControl
{
    private readonly ClipboardService _clipboard;
    private readonly Func<bool> _enabled;
    private int _message;
    private const string Hint = "Click an item to copy it again";

    internal ClipboardView(ClipboardService clipboard, Func<bool> enabled)
    {
        InitializeComponent();
        (_clipboard, _enabled) = (clipboard, enabled);
        clipboard.History.Changed += Refresh;
        Status.Text = Hint;
        ClearAll.Click += (_, _) => clipboard.History.Clear();
        IsVisibleChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        if (!IsVisible) { Rows.Children.Clear(); return; }
        var items = _clipboard.History.Items;
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Filled.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = _enabled() ? "Nothing copied yet" : "Clipboard history is off";
        EmptyText.Text = _enabled() ? "Text, images and files you copy show up here until you quit." : "You can turn it on in Settings.";
        Rows.Children.Clear();
        foreach (var entry in items) Rows.Children.Add(Row(entry));
    }

    private Button Row(ClipEntry entry)
    {
        UIElement lead = entry.Payload is BitmapSource image
            ? new Border { Width = 34, Height = 24, CornerRadius = new(5), Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill } }
            : new Path
            {
                Style = (Style)FindResource("LineIcon"), Margin = new(5, 0, 5, 0),
                Data = (Geometry)FindResource(entry.Kind == ClipKind.Files ? "Tray" : "Lines"),
            };
        var label = new TextBlock { Text = entry.Label, FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 0) };
        var content = new DockPanel { Children = { lead, label } };
        var row = new Button
        {
            Style = (Style)FindResource("Chip"), Height = 34, Padding = new(8, 0, 12, 0), Margin = new(0, 0, 6, 4),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content,
        };
        AutomationProperties.SetName(row, $"Copy {entry.Label}");
        row.Click += async (_, _) =>
        {
            var ok = await _clipboard.Copy(entry);
            Status.Text = ok ? "Copied" : "Another app is using the clipboard. Try again.";
            Scroll.ScrollToTop();
            var message = ++_message;
            await Task.Delay(1500);
            if (message == _message) Status.Text = Hint;
        };
        return row;
    }
}
