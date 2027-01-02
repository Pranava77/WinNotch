using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WinNotch.Interop;
using WinNotch.Services;

namespace WinNotch.Views;

/// <summary>The latest notifications from other apps.</summary>
public partial class MessagesView : UserControl
{
    private readonly NotificationService _notifications;

    internal event Action? Opened;
    internal event Action<string>? CodeWanted;

    internal MessagesView(NotificationService notifications)
    {
        InitializeComponent();
        _notifications = notifications;
        notifications.Changed += Refresh;
        ClearAll.Click += (_, _) => notifications.Clear();
        Allow.Click += (_, _) => { OpenPrivacySettings(); Opened?.Invoke(); };
        IsVisibleChanged += (_, _) => Refresh();
    }

    /// <summary>Only the PC's owner can allow it, on this page of Windows' settings.</summary>
    internal static void OpenPrivacySettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Error("Opening Windows settings", e); }
    }

    private void Refresh()
    {
        Rows.Children.Clear();
        if (!IsVisible) return;
        var all = _notifications.Recent;
        var refused = _notifications.Refused;
        Empty.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Filled.Visibility = all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = refused ? "Windows has to allow this first" : "Nothing new";
        EmptyText.Text = refused ? "Turn on both switches for notification access at the top of that page." : "Notifications from your apps show up here until you quit.";
        Allow.Visibility = refused ? Visibility.Visible : Visibility.Collapsed;
        foreach (var n in all) Rows.Children.Add(Row(n));
    }

    private Grid Row(AppNotification n)
    {
        var icon = new Image { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
        ShowIcon(icon, n);
        // A bell until the app's own icon is there, and for apps without one.
        var bell = new System.Windows.Shapes.Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Bell"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        bell.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Image.Source)) { Source = icon, Converter = new NoIcon() });
        var picture = new Grid { Width = 24, Children = { bell, icon } };
        var time = new TextBlock { Text = $"{n.Time:t}", FontSize = 12, Foreground = (Brush)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, n.Code is null ? 0 : 112, 0) };
        DockPanel.SetDock(time, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
        text.Children.Add(new TextBlock { FontSize = 13, Foreground = Brushes.White, Inlines = { new Run(n.Title) { FontWeight = FontWeights.SemiBold }, new Run(n.Title == n.App ? "" : $"   {n.App}") { Foreground = (Brush)FindResource("Dim"), FontSize = 12 } } });
        if (n.Text.Length > 0) text.Children.Add(new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("Dim"), Text = Core.Format.Preview(n.Text) });
        var open = new Button
        {
            Style = (Style)FindResource("Chip"), Height = 44, Padding = new(10, 0, 12, 0), Margin = new(0, 0, 6, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new DockPanel { Children = { picture, time, text } }, ToolTip = n.Text.Length > 0 ? n.Text : null,
        };
        AutomationProperties.SetName(open, $"Open {n.App}: {n.Title}");
        open.Click += (_, _) => { _notifications.Open(n); Opened?.Invoke(); };
        var row = new Grid { Children = { open } };
        if (n.Code is { } code)
        {
            var copy = new Button { Style = (Style)FindResource("Chip"), Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), Height = 28, Padding = new(10, 0, 10, 0), Width = 106, FontSize = 12, Content = $"Copy {code}", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 14, 4) };
            copy.Click += (_, _) => { CodeWanted?.Invoke(code); copy.Content = "Copied"; };
            row.Children.Add(copy);
        }
        return row;
    }

    private sealed class NoIcon : System.Windows.Data.IValueConverter
    {
        public object Convert(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) => value is null ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    private static async void ShowIcon(Image image, AppNotification n)
    {
        image.Source = null;
        if (n.AppId.Length > 0) image.Source = await AppLook.Icon(Shell.AppsFolder + n.AppId);
    }
}
