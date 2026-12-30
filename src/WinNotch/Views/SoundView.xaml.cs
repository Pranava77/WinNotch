using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinNotch.Services;

namespace WinNotch.Views;

/// <summary>A volume slider for each app, and a list of the speakers and headphones to play through.</summary>
public partial class SoundView : UserControl
{
    private sealed record Row(Grid Panel, PillSlider Slider, Button Mute, Path Icon) { public SoundApp App = null!; }

    private readonly SoundService _sound;
    private readonly Dictionary<string, Row> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<SoundOutput> _shown = [];

    internal SoundView(SoundService sound)
    {
        InitializeComponent();
        _sound = sound;
        // Only while this page is on the screen, so it costs nothing the rest of the time.
        _look.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Refresh(); _look.Start(); } else _look.Stop(); };
    }

    private void Refresh()
    {
        // Reading replaces the list, so wait until a slider is let go.
        if (_rows.Values.Any(r => r.Slider.Dragging)) return;
        _sound.Read();
        Show();
    }

    private void Show()
    {
        var apps = _sound.Apps;
        NoApps.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var gone in _rows.Keys.Where(k => apps.All(a => !string.Equals(a.Key, k, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            AppRows.Children.Remove(_rows[gone].Panel);
            _rows.Remove(gone);
        }
        for (var i = 0; i < apps.Count; i++)
        {
            if (!_rows.TryGetValue(apps[i].Key, out var row)) AppRows.Children.Insert(i, (_rows[apps[i].Key] = row = NewRow(apps[i])).Panel);
            row.App = apps[i];
            ShowLevel(row);
        }

        // Rebuilding only on a change keeps the keyboard focus.
        if (_shown.SequenceEqual(_sound.Outputs) && OutputRows.Children.Count > 0) return;
        _shown = _sound.Outputs;
        NoOutputs.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OutputRows.Children.Clear();
        foreach (var output in _shown) OutputRows.Children.Add(OutputRow(output));
    }

    private void ShowLevel(Row row)
    {
        row.Slider.Show(row.App.Level);
        row.Slider.Opacity = row.App.Muted ? 0.45 : 1;
        row.Icon.Data = (Geometry)FindResource(row.App.Muted ? "Muted" : "Speaker");
        row.Mute.ToolTip = row.App.Muted ? "Unmute" : "Mute";
    }

    private Row NewRow(SoundApp app)
    {
        var picture = new Image { Width = 18, Height = 18 };
        var plain = new Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Speaker"), LayoutTransform = new ScaleTransform(0.75, 0.75) };
        TextElementColour(plain, "Dim");
        var name = new TextBlock { Text = app.Name, FontSize = 12.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 8, 0) };
        var icon = new Path { Style = (Style)FindResource("LineIcon"), LayoutTransform = new ScaleTransform(0.75, 0.75) };
        var mute = new Button { Style = (Style)FindResource("IconButton"), Width = 28, Height = 26, Margin = new(6, 0, 4, 0), Content = icon };
        var slider = new PillSlider { VerticalAlignment = VerticalAlignment.Center };
        var panel = new Grid
        {
            Height = 28,
            ColumnDefinitions = { new() { Width = new(18) }, new() { Width = new(118) }, new(), new() { Width = GridLength.Auto } },
            Children = { plain, picture, name, slider, mute },
        };
        Grid.SetColumn(name, 1); Grid.SetColumn(slider, 2); Grid.SetColumn(mute, 3);
        var row = new Row(panel, slider, mute, icon) { App = app };
        Name(app.Name);
        slider.Moved += level => { _sound.SetLevel(row.App, level); ShowLevel(row); };
        mute.Click += (_, _) => { _sound.ToggleMute(row.App); ShowLevel(row); };
        if (app.Program is { } program) Look(program);
        return row;

        void Name(string text)
        {
            name.Text = text;
            name.ToolTip = text;
            AutomationProperties.SetName(slider, $"Volume of {text}");
            AutomationProperties.SetName(mute, $"Mute {text}");
        }

        async void Look(string file)
        {
            if (await AppLook.Name(file) is { Length: > 0 } known) Name(known);
            if (await AppLook.Icon(file) is { } image) { picture.Source = image; plain.Visibility = Visibility.Collapsed; }
        }
    }

    private RadioButton OutputRow(SoundOutput output)
    {
        var icon = new Path
        {
            Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource(output.Headphones ? "Headphones" : "Speaker"), LayoutTransform = new ScaleTransform(0.75, 0.75),
        };
        var row = new RadioButton
        {
            Style = (Style)FindResource("Row"), GroupName = "Outputs", IsChecked = output.Current, ToolTip = output.Name,
            Content = new DockPanel { Children = { icon, new TextBlock { Text = output.Name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) } } },
        };
        AutomationProperties.SetName(row, output.Name);
        // After this click is over, because it replaces the rows.
        row.Checked += (_, _) => Dispatcher.BeginInvoke(() => { _sound.Use(output); _shown = []; Show(); });
        return row;
    }

    private void TextElementColour(DependencyObject o, string brush) => System.Windows.Documents.TextElement.SetForeground(o, (Brush)FindResource(brush));
}
