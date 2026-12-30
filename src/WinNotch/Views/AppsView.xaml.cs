using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WinNotch.Core;
using WinNotch.Services;

namespace WinNotch.Views;

/// <summary>Favourite apps, files and folders. A click opens one.</summary>
public partial class AppsView : UserControl
{
    private readonly Favourites _favourites;

    internal event Action? AddRequested;
    /// <summary>Something was opened, so the notch can close.</summary>
    internal event Action? Opened;
    /// <summary>Windows could not open this one.</summary>
    internal event Action<Favourite>? Failed;

    internal AppsView(Favourites favourites)
    {
        InitializeComponent();
        _favourites = favourites;
        AddFirst.Click += (_, _) => AddRequested?.Invoke();
        favourites.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        Tiles.Children.Clear();
        var any = _favourites.Items.Count > 0;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Scroll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        foreach (var f in _favourites.Items) Tiles.Children.Add(Tile(f));
        if (!any || _favourites.Full) return;
        var add = NewTile(new Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Plus") }, "Add");
        AutomationProperties.SetName(add, "Add a favourite");
        add.Click += (_, _) => AddRequested?.Invoke();
        Tiles.Children.Add(add);
    }

    private Button NewTile(UIElement picture, string name) => new()
    {
        Style = (Style)FindResource("ButtonBase"), Tag = "12", Width = 76, Height = 62, Margin = new(0, 0, 3, 3),
        Content = new Grid
        {
            Width = 76, Height = 62,
            Children =
            {
                new Border { Child = picture, Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 6, 0, 0) },
                new TextBlock { Text = name, FontSize = 11, Foreground = Brushes.White, MaxWidth = 70, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 5) },
            },
        },
    };

    private Button Tile(Favourite f)
    {
        var picture = new Image { Width = 32, Height = 32 };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        // Shown until the icon arrives, and for good when there is none.
        var plain = new Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Apps"), Opacity = 0.5 };
        var tile = NewTile(new Grid { Children = { plain, picture } }, f.Name);
        tile.ToolTip = f.Name;
        AutomationProperties.SetName(tile, $"Open {f.Name}");
        var remove = new Button
        {
            Style = (Style)FindResource("IconButton"), Background = (Brush)FindResource("Fill"), Width = 20, Height = 20, Tag = "10", Visibility = Visibility.Hidden, ToolTip = "Remove from favourites",
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 2, 2, 0),
            Content = new Path { Style = (Style)FindResource("LineIcon"), Data = (Geometry)FindResource("Close"), LayoutTransform = new ScaleTransform(0.55, 0.55) },
        };
        AutomationProperties.SetName(remove, $"Remove {f.Name}");
        remove.Click += (_, e) => { e.Handled = true; _favourites.Remove(f.Target); };
        ((Grid)tile.Content).Children.Add(remove);
        tile.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
        tile.MouseLeave += (_, _) => remove.Visibility = Visibility.Hidden;
        tile.Click += (_, _) => Open(f);
        tile.KeyDown += (_, e) => { if (e.Key == Key.Delete) _favourites.Remove(f.Target); };
        Look();
        return tile;

        async void Look()
        {
            picture.Source = await AppLook.Icon(f.Target);
            if (picture.Source is not null) plain.Visibility = Visibility.Collapsed;
        }
    }

    private async void Open(Favourite f)
    {
        Opened?.Invoke();
        try { await Task.Run(() => Process.Start(new ProcessStartInfo(f.Target) { UseShellExecute = true })?.Dispose()); }
        catch (Exception e) { Log.Error("Opening a favourite", e); Failed?.Invoke(f); }
    }
}
