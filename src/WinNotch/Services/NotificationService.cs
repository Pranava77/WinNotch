using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WinNotch.Core;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <param name="AppId">What opens the app, or empty when Windows does not say.</param>
/// <param name="Code">The login code in it, if there is one.</param>
internal sealed record AppNotification(uint Id, string App, string AppId, string Title, string Text, string? Code, DateTime Time);

/// <summary>
/// What other apps tell you, read from Windows itself once its owner allows that in Windows' privacy settings. Kept in
/// memory only. Windows offers its "something changed" event only to apps from the Store, so this looks at the version
/// number of Windows' list of notifications, which costs next to nothing, and reads the list when that number changes.
/// </summary>
internal sealed class NotificationService : IDisposable
{
    private const int Keep = 30;
    private readonly Settings _settings;
    private readonly DispatcherTimer _look;
    private readonly List<AppNotification> _recent = [];
    private HashSet<uint>? _known;   // null until the first look, which only learns what is there already
    private ChangeCounter? _counter;
    private long _version;
    private int _rounds;
    private bool _reading;

    public NotificationService(Dispatcher ui, Settings settings)
    {
        _settings = settings;
        _look = new(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => Look(), ui);
        _look.Stop();
    }

    /// <summary>It is switched on, but Windows does not let WinNotch read notifications.</summary>
    public bool Refused { get; private set; }
    /// <summary>The newest first.</summary>
    public IReadOnlyList<AppNotification> Recent => _recent;
    /// <summary>Every app that has said something since the start, also the quiet ones.</summary>
    public SortedSet<string> Apps { get; } = new(StringComparer.CurrentCultureIgnoreCase);

    public event Action? Changed;
    public event Action<AppNotification>? Arrived;

    /// <summary>Follows the setting. Turning it on makes Windows ask, or say what its privacy settings are.</summary>
    public async void Update()
    {
        if (_settings.Notifications == _look.IsEnabled) return;
        if (!_settings.Notifications)
        {
            _look.Stop();
            _counter?.Dispose();
            (_counter, _known, Refused) = (null, null, false);
            _recent.Clear();
            Changed?.Invoke();
            return;
        }
        _look.Start();
        try { await UserNotificationListener.Current.RequestAccessAsync(); }
        catch (Exception e) { Log.Note($"Asking to read notifications: {e.Message}"); }
        Look();
    }

    private async void Look()
    {
        if (_reading || !_settings.Notifications) return;
        _reading = true;
        try
        {
            // The answer to this can change at any moment in Windows' settings.
            var refused = _rounds++ % 5 == 0 || Refused ? UserNotificationListener.Current.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed : Refused;
            if (refused != Refused || _rounds == 1) { Refused = refused; Changed?.Invoke(); }
            if (refused) { _known = null; return; }
            _counter ??= new();
            var version = _counter.Read();
            // Without the number, read the list itself now and then.
            if (_known is not null && (version is null ? _rounds % 4 != 0 : version == _version)) return;
            _version = version ?? 0;
            var all = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
            if (!_settings.Notifications) return;
            var (before, now) = (_known, new HashSet<uint>());
            foreach (var n in all)
            {
                now.Add(n.Id);
                if (before is not null && !before.Contains(n.Id) && Read(n) is { } fresh) Add(fresh);
            }
            _known = now;
        }
        catch (Exception e) { Log.Note($"Reading notifications: {e.Message}"); _known ??= []; }
        finally { _reading = false; }
    }

    private static AppNotification? Read(UserNotification n)
    {
        var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text.Trim()).Where(t => t.Length > 0).ToList();
        if (texts is not { Count: > 0 }) return null;
        string app = "Windows", id = "";
        try { if (n.AppInfo is { } info) (app, id) = (info.DisplayInfo.DisplayName, info.AppUserModelId); }
        catch (Exception e) when (e is COMException or NullReferenceException) { /* an app that has just been removed */ }
        return new(n.Id, app, id, texts[0], string.Join("\n", texts.Skip(1)), LoginCode.Find(string.Join("\n", texts)), DateTime.Now);
    }

    private void Add(AppNotification n)
    {
        Apps.Add(n.App);
        if (_settings.QuietApps.Contains(n.App, StringComparer.CurrentCultureIgnoreCase)) return;
        _recent.Insert(0, n);
        if (_recent.Count > Keep) _recent.RemoveAt(Keep);
        Changed?.Invoke();
        Arrived?.Invoke(n);
    }

    /// <summary>Opens the app it came from, and takes it out of Windows' own list too.</summary>
    public void Open(AppNotification n)
    {
        if (n.AppId.Length > 0)
            Task.Run(() =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Shell.AppsFolder + n.AppId) { UseShellExecute = true })?.Dispose(); }
                catch (Exception e) { Log.Note($"Opening {n.App}: {e.Message}"); }
            });
        try { UserNotificationListener.Current.RemoveNotification(n.Id); }
        catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException) { /* gone already */ }
        Remove(n);
    }

    public void Remove(AppNotification n) { if (_recent.Remove(n)) Changed?.Invoke(); }

    public void Clear() { _recent.Clear(); Changed?.Invoke(); }

    public void Dispose() { _look.Stop(); _counter?.Dispose(); }

    /// <summary>A number that goes up whenever Windows' list of notifications changes. It reads the number and nothing else.</summary>
    private sealed class ChangeCounter : IDisposable
    {
        private const string Sqlite = "winsqlite3";   // part of Windows
        [DllImport(Sqlite)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Sqlite)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport(Sqlite)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport(Sqlite)] private static extern long sqlite3_column_int64(IntPtr statement, int column);
        [DllImport(Sqlite)] private static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Sqlite)] private static extern int sqlite3_close_v2(IntPtr db);

        private IntPtr _db;

        public ChangeCounter()
        {
            const int readOnly = 1;
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
            try { if (sqlite3_open_v2(file, out _db, readOnly, IntPtr.Zero) != 0) Dispose(); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _db = IntPtr.Zero; }
        }

        public long? Read()
        {
            if (_db == IntPtr.Zero || sqlite3_prepare_v2(_db, "pragma data_version", -1, out var statement, IntPtr.Zero) != 0) return null;
            try { return sqlite3_step(statement) == 100 ? sqlite3_column_int64(statement, 0) : null; }
            finally { sqlite3_finalize(statement); }
        }

        public void Dispose() { if (_db != IntPtr.Zero) sqlite3_close_v2(_db); _db = IntPtr.Zero; }
    }
}
