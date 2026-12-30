using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using WinNotch.Core;
using WinNotch.Interop;
using WinNotch.Services;

namespace WinNotch;

/// <summary>Picks favourites from the installed apps. It stays open, so several can be added in a row.</summary>
public partial class AddFavouriteWindow : Window
{
    /// <summary>An installed app. Its icon is read when its row first comes into view.</summary>
    private sealed class Entry(Favourite app) : INotifyPropertyChanged
    {
        private ImageSource? _icon;
        private bool _asked;
        public Favourite App => app;
        public string Name => app.Name;
        public ImageSource? Icon { get { if (!_asked) Load(); return _icon; } }
        public event PropertyChangedEventHandler? PropertyChanged;

        private async void Load()
        {
            _asked = true;
            _icon = await AppLook.Icon(app.Target);
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
        }
    }

    private readonly Favourites _favourites;
    private List<Entry> _apps = [];

    internal AddFavouriteWindow(Favourites favourites)
    {
        InitializeComponent();
        _favourites = favourites;
        SearchBox.TextChanged += (_, _) => Filter();
        AppList.MouseDoubleClick += (_, _) => AddSelected();
        AppList.SelectionChanged += (_, _) => AddButton.IsEnabled = AppList.SelectedItem is not null;
        AddButton.IsEnabled = false;
        AddButton.Click += (_, _) => AddSelected();
        DoneButton.Click += (_, _) => Close();
        FileButton.Click += (_, _) =>
        {
            // Keep a shortcut as it is, because it can hold options for the program.
            var d = new OpenFileDialog { Title = "Add a file or program", DereferenceLinks = false };
            if (d.ShowDialog(this) == true) Add(new(Path.GetFileNameWithoutExtension(d.FileName), d.FileName));
        };
        FolderButton.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Add a folder" };
            if (d.ShowDialog(this) == true) Add(new(Path.GetFileName(d.FolderName.TrimEnd('\\')) is { Length: > 0 } name ? name : d.FolderName, d.FolderName));
        };
        Loaded += (_, _) => { SearchBox.Focus(); Find(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.UseDarkTitle(new WindowInteropHelper(this).Handle);
    }

    private async void Find()
    {
        try { _apps = (await Task.Run(Shell.InstalledApps)).Select(a => new Entry(a)).ToList(); }
        catch (Exception e) { Log.Error("Listing the installed apps", e); }
        Status.Text = _apps.Count > 0 ? "" : "Windows did not give a list of apps. You can still add a file or folder.";
        Filter();
    }

    private void Filter()
    {
        var text = SearchBox.Text.Trim();
        AppList.ItemsSource = text.Length == 0 ? _apps : _apps.Where(a => a.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        // Then Enter adds the first match.
        if (text.Length > 0) AppList.SelectedIndex = AppList.Items.Count > 0 ? 0 : -1;
    }

    private void AddSelected() { if (AppList.SelectedItem is Entry e) Add(e.App); }

    private void Add(Favourite f) => Status.Text = _favourites.Has(f.Target) ? $"{f.Name} is already there."
        : _favourites.Add(f) ? $"Added {f.Name}." : $"There is room for {Favourites.Capacity} favourites. Remove one first.";
}
