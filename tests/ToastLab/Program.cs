using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
void Say(string s) => Console.WriteLine($"LAB {s}");
var l = UserNotificationListener.Current; Say($"{l.GetAccessStatus()}");
var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
Say($"open {Db.sqlite3_open_v2(file, out var db, 1, null)}");
List<string> Q(string sql) { var r = new List<string>(); var rc = Db.sqlite3_prepare_v2(db, sql, -1, out var st, IntPtr.Zero); if (rc != 0) return [$"error {rc} {Marshal.PtrToStringUTF8(Db.sqlite3_errmsg(db))}"]; while (Db.sqlite3_step(st) == 100) r.Add(string.Join(" ; ", Enumerable.Range(0, Db.sqlite3_column_count(st)).Select(i => { var s = Marshal.PtrToStringUTF8(Db.sqlite3_column_text(st, i)) ?? "null"; return s.Length > 90 ? s[..90] : s; }))); Db.sqlite3_finalize(st); return r; }
foreach (var x in Q("select name, sql from sqlite_master where type='table'")) Say($"table {x}");
foreach (var t in new[] { "Notification", "NotificationHandler" }) Say($"{t}: {string.Join(", ", Q($"select name from pragma_table_info('{t}')"))}");
void Toast(string id, string a) { var x = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02); var t = x.GetElementsByTagName("text"); t[0].AppendChild(x.CreateTextNode(a)); t[1].AppendChild(x.CreateTextNode("Your code is 482913")); ToastNotificationManager.CreateToastNotifier(id).Show(new ToastNotification(x)); }
var clock = Stopwatch.StartNew();
foreach (var id in new[] { @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", "Lab.Registered", "com.lab.Shortcut" })
{
    var was = Q("pragma data_version")[0]; var at = clock.ElapsedMilliseconds;
    try { Toast(id, id); } catch (Exception e) { Say($"{id}: {e.Message}"); continue; }
    while (Q("pragma data_version")[0] == was && clock.ElapsedMilliseconds - at < 4000) await Task.Delay(20);
    Say($"{id}: data_version {was} -> {Q("pragma data_version")[0]} after {clock.ElapsedMilliseconds - at} ms"); await Task.Delay(150);
    var n = (await l.GetNotificationsAsync(NotificationKinds.Toast)).LastOrDefault(); if (n is null) { Say("none"); continue; }
    string app; try { app = n.AppInfo is null ? "AppInfo null" : $"{n.AppInfo.DisplayInfo.DisplayName} [{n.AppInfo.AppUserModelId}]"; } catch (Exception e) { app = e.Message; }
    Say($"   id {n.Id} {app}; db: {string.Join(" // ", Q($"select n.Id, n.Type, h.PrimaryId, h.WNSId, h.HandlerType from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Id = {n.Id}"))}");
}
Say("all: " + string.Join(" // ", Q("select n.Id, n.Type, n.[Order], h.PrimaryId from Notification n join NotificationHandler h on h.RecordId = n.HandlerId")));
var cpu = Process.GetCurrentProcess().TotalProcessorTime; for (var i = 0; i < 1000; i++) Q("pragma data_version"); Say($"1000 version reads cost {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds} ms of CPU");
static class Db
{
    const string L = "winsqlite3"; const CallingConvention C = CallingConvention.StdCall;
    [DllImport(L, CallingConvention = C)] public static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string f, out IntPtr db, int flags, string? vfs);
    [DllImport(L, CallingConvention = C)] public static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int n, out IntPtr st, IntPtr tail);
    [DllImport(L, CallingConvention = C)] public static extern int sqlite3_step(IntPtr st);
    [DllImport(L, CallingConvention = C)] public static extern int sqlite3_finalize(IntPtr st);
    [DllImport(L, CallingConvention = C)] public static extern int sqlite3_column_count(IntPtr st);
    [DllImport(L, CallingConvention = C)] public static extern IntPtr sqlite3_column_text(IntPtr st, int i);
    [DllImport(L, CallingConvention = C)] public static extern IntPtr sqlite3_errmsg(IntPtr db);
}
