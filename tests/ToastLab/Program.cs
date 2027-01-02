using System.Diagnostics;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
void Say(string s) => Console.WriteLine($"LAB {s}");
var l = UserNotificationListener.Current;
Say($"status before {l.GetAccessStatus()}");
var ask = l.RequestAccessAsync().AsTask(); Say($"asked: {(await Task.WhenAny(ask, Task.Delay(8000)) == ask ? ask.Result.ToString() : "no answer")}");
try { l.NotificationChanged += (_, e) => Say($"EVENT {e.ChangeKind} {e.UserNotificationId}"); Say("event subscribed"); } catch (Exception e) { Say($"event: {e.GetType().Name} {e.Message}"); }
var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications");
Say($"folder {Directory.Exists(dir)}: {string.Join(", ", Directory.Exists(dir) ? Directory.GetFiles(dir).Select(Path.GetFileName) : [])}");
var clock = Stopwatch.StartNew();
using var w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName }; w.Changed += (_, e) => Say($"  file {e.Name} at {clock.ElapsedMilliseconds}"); w.EnableRaisingEvents = true;
void Toast(string a, string b) { var x = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02); var t = x.GetElementsByTagName("text"); t[0].AppendChild(x.CreateTextNode(a)); t[1].AppendChild(x.CreateTextNode(b)); ToastNotificationManager.CreateToastNotifier(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe").Show(new ToastNotification(x)); }
for (var i = 0; i < 3; i++)
{
    try { Toast($"Hello {i}", "Your code is 482913"); Say($"sent at {clock.ElapsedMilliseconds}"); } catch (Exception e) { Say($"send: {e.Message}"); }
    for (var k = 0; k < 12; k++)
    {
        await Task.Delay(150); var t0 = Stopwatch.GetTimestamp();
        try
        {
            var all = await l.GetNotificationsAsync(NotificationKinds.Toast); var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (k is 0 or 1 or 11) { Say($"{clock.ElapsedMilliseconds}: {all.Count} in {ms:0.0} ms"); foreach (var n in all) { var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text); string app; try { app = $"{n.AppInfo.DisplayInfo.DisplayName} [{n.AppInfo.AppUserModelId}] logo {(await n.AppInfo.DisplayInfo.GetLogo(new(64, 64)).OpenReadAsync()).Size}"; } catch (Exception e) { app = e.Message; } Say($"   {n.Id} {app}: {string.Join(" | ", texts ?? ["no texts"])}"); } }
        }
        catch (Exception e) { Say($"get: {e.GetType().Name} {e.Message}"); break; }
    }
}
var cpu = Process.GetCurrentProcess().TotalProcessorTime; try { for (var i = 0; i < 50; i++) await l.GetNotificationsAsync(NotificationKinds.Toast); Say($"50 reads cost {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds} ms of CPU"); } catch (Exception e) { Say(e.Message); }
