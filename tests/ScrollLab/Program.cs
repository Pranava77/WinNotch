using System.IO;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using F = System.Windows.Forms;

static class Lab
{
    [StructLayout(LayoutKind.Sequential)] struct MI { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public MI M; }
    [StructLayout(LayoutKind.Sequential)] struct SI { public int Size, Mask, Min, Max; public uint Page; public int Pos, Track; }
    [DllImport("user32")] static extern uint SendInput(uint n, in INPUT i, int size);
    [DllImport("user32")] static extern bool GetScrollInfo(IntPtr h, int bar, ref SI si);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    static void Wheel(int d) => SendInput(1, new INPUT { M = new() { Data = (uint)d, Flags = 0x800 } }, Marshal.SizeOf<INPUT>());
    static double Bar(IntPtr h) { var s = new SI { Size = 28, Mask = 0x17 }; GetScrollInfo(h, 1, ref s); return s.Pos; }
    static readonly Stopwatch W = Stopwatch.StartNew();
    static void Until(double ms) { while (W.Elapsed.TotalMilliseconds < ms) if (ms - W.Elapsed.TotalMilliseconds > 2) Thread.Sleep(1); else Thread.SpinWait(50); }

    // One flick: fingers for 300 ms, then a glide that dies out. Points for each 8 ms.
    static List<int> Flick()
    {
        var list = new List<int>();
        for (var i = 0; i < 38; i++) list.Add((int)Math.Round(14 * Math.Sin(Math.PI / 2 * i / 38)));
        for (var v = 14.0; v > 0.5; v *= 0.975) list.Add((int)Math.Round(v));
        return list;
    }
    static void Play(string mode)
    {
        var pts = Flick(); var t0 = W.Elapsed.TotalMilliseconds; double rest = 0; var held = 0; var random = new Random(3); var next = 0.0;
        var glide = new WinNotch.Core.Drop.ControlGlide(); var total = 0;
        WinNotch.Interop.Ticker? ticker = mode.EndsWith("glide") ? new(8, () => { lock (glide) { var up = glide.Next(W.Elapsed.TotalMilliseconds).Up; total += up; if (up != 0) Wheel(up); } }) : null;
        ticker?.Start();
        void Send(int n) { if (ticker is null) Wheel(-n); else lock (glide) glide.Add(0, -n, W.Elapsed.TotalMilliseconds); }
        for (var i = 0; i < pts.Count; i++)
        {
            Until(t0 + i * 8);
            rest += pts[i] * 2.4; var whole = (int)rest; rest -= whole; held += whole;
            if (mode is "exact" or "steadyglide") { if (held > 0) Send(held); held = 0; }
            else if (mode is "burst" or "glide") { if (i * 8 >= next) { if (held > 0) Send(held); held = 0; next = i * 8 + random.Next(10, 90); } }
            else while (held >= 120) { Wheel(-120); held -= 120; }
        }
        if (mode is "burst" or "glide" && held > 0) Send(held);
        if (ticker is not null) { Thread.Sleep(300); ticker.Dispose(); Console.WriteLine($"glided {total}"); }
    }

    [STAThread]
    static void Main()
    {
        timeBeginPeriod(1);
        Console.WriteLine($"flick: {Flick().Count} events, {Flick().Sum()} points, {Flick().Sum() * 2.4 / 120:0.0} steps; lines {F.SystemInformation.MouseWheelScrollLines}");
        Edge();
        Environment.Exit(0);
    }

    static void Pump(int ms, Action? each = null) { var end = W.ElapsedMilliseconds + ms; while (W.ElapsedMilliseconds < end) { F.Application.DoEvents(); System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); each?.Invoke(); Thread.Sleep(2); } }

    static void Measure(string name, Func<double> at)
    {
        (double, int, int) Run(Action send)
        {
            var from = at(); var last = from; var moves = 0; var got = 0;
            var t = Task.Run(send);
            while (!t.IsCompleted) Pump(6, () => { var a = at(); if (a != last) { moves++; last = a; } });
            Pump(500, () => { var a = at(); if (a != last) { moves++; last = a; } });
            return (last - from, moves, got);
        }
        Pump(300);
        var full = Run(() => { for (var i = 0; i < 3; i++) { Wheel(-120); Thread.Sleep(100); } });
        var small = Run(() => { for (var i = 0; i < 60; i++) { Wheel(-6); Thread.Sleep(8); } });
        var forty = Run(() => { for (var i = 0; i < 9; i++) { Wheel(-40); Thread.Sleep(30); } });
        Console.WriteLine($"{name,-24} 3x120: {full.Item1,7:0.##} in {full.Item2,3} moves | 60x6: {small.Item1,7:0.##} in {small.Item2,3} | 9x40: {forty.Item1,7:0.##} in {forty.Item2,3}");
    }

    static void Programs()
    {
        var lines = string.Join("\r\n", Enumerable.Range(0, 5000).Select(i => $"line {i}"));
        void Form(string name, F.Control c, Func<double>? at = null)
        {
            try
            {
                using var f = new F.Form { StartPosition = F.FormStartPosition.Manual, Bounds = new(100, 100, 600, 500), TopMost = true };
                c.Dock = F.DockStyle.Fill; f.Controls.Add(c); f.Show(); f.Activate(); c.Focus(); SetCursorPos(350, 350);
                Measure(name, at ?? (() => Bar(c.Handle)));
            }
            catch (Exception e) { Console.WriteLine($"{name}: {e.Message}"); }
        }
        Form("Edit (Notepad-like)", new F.TextBox { Multiline = true, ScrollBars = F.ScrollBars.Both, Text = lines });
        Form("RichEdit", new F.RichTextBox { Text = lines });
        var lv = new F.ListView { View = F.View.Details }; lv.Columns.Add("a", 300); lv.Items.AddRange(Enumerable.Range(0, 3000).Select(i => new F.ListViewItem($"item {i}")).ToArray());
        Form("ListView", lv);
        var tv = new F.TreeView(); for (var i = 0; i < 3000; i++) tv.Nodes.Add($"node {i}");
        Form("TreeView", tv);
        var lb = new F.ListBox(); lb.Items.AddRange(Enumerable.Range(0, 3000).Select(i => (object)$"item {i}").ToArray());
        Form("ListBox", lb, () => lb.TopIndex);
        var panel = new F.Panel { AutoScroll = true, AutoScrollMinSize = new(100, 90000) };
        Form("WinForms panel", panel, () => -panel.AutoScrollPosition.Y);
        var dg = new F.DataGridView(); dg.Columns.Add("a", "a"); dg.Rows.Add(3000);
        Form("DataGridView", dg, () => dg.FirstDisplayedScrollingRowIndex);
        var sv = new System.Windows.Controls.ScrollViewer { Content = new System.Windows.Controls.Border { Height = 90000, Background = System.Windows.Media.Brushes.White } };
        var w = new System.Windows.Window { Left = 100, Top = 100, Width = 600, Height = 500, Topmost = true, Content = sv }; w.Show(); SetCursorPos(350, 350);
        Measure("WPF", () => sv.VerticalOffset); w.Close();
    }

    static void Explorer()
    {
        try
        {
            var dir = Directory.CreateTempSubdirectory("lab").FullName; for (var i = 0; i < 1500; i++) File.WriteAllText($"{dir}\\file {i}.txt", "");
            Process.Start("explorer.exe", dir); Thread.Sleep(6000);
            var root = System.Windows.Automation.AutomationElement.RootElement.FindFirst(System.Windows.Automation.TreeScope.Children, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "CabinetWClass"));
            var list = root?.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "UIItemsView"));
            if (list is null) { Console.WriteLine("Explorer: no list"); return; }
            var r = list.Current.BoundingRectangle; SetCursorPos((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
            var sp = (System.Windows.Automation.ScrollPattern)list.GetCurrentPattern(System.Windows.Automation.ScrollPattern.Pattern);
            Measure("Explorer (percent x10)", () => sp.Current.VerticalScrollPercent * 10);
            ((System.Windows.Automation.WindowPattern)root!.GetCurrentPattern(System.Windows.Automation.WindowPattern.Pattern)).Close();
        }
        catch (Exception e) { Console.WriteLine($"Explorer: {e.Message}"); }
    }

    static void Edge()
    {
        var http = new HttpListener(); http.Prefixes.Add("http://localhost:48999/"); http.Start();
        var ready = new ManualResetEventSlim(); var results = new System.Collections.Concurrent.BlockingCollection<string>(); var go = "";
        const string page = """
<!doctype html><body style="margin:0;background:repeating-linear-gradient(#fff 0 40px,#ccc 40px 80px);height:200000px"><script>
let rec=null; addEventListener('wheel',e=>{if(rec)rec.w++},{passive:true});
function f(t){ if(rec) rec.s.push([t,scrollY]); requestAnimationFrame(f)} requestAnimationFrame(f);
async function loop(){ let was=''; for(;;){ const g=await (await fetch('/go')).text(); if(g!==was){ if(rec){ await fetch('/done',{method:'POST',body:JSON.stringify(rec)}); rec=null } if(g) rec={w:0,s:[]}; was=g } await new Promise(r=>setTimeout(r,60)) } } loop();
</script>
""";
        new Thread(() => { while (true) { var c = http.GetContext(); var body = page; if (c.Request.Url!.AbsolutePath == "/go") { ready.Set(); body = go; } else if (c.Request.Url.AbsolutePath == "/done") { results.Add(new StreamReader(c.Request.InputStream).ReadToEnd()); body = ""; } else c.Response.ContentType = "text/html"; var b = Encoding.UTF8.GetBytes(body); c.Response.OutputStream.Write(b); c.Response.Close(); } }) { IsBackground = true }.Start();
        var edge = Process.Start(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", $"--user-data-dir={Path.GetTempPath()}edgelab --no-first-run --window-position=50,50 --window-size=900,650 --app=http://localhost:48999/");
        if (!ready.Wait(30000)) { Console.WriteLine("Edge did not start"); return; }
        Thread.Sleep(3000); SetCursorPos(450, 400);
        foreach (var mode in new[] { "burst", "glide", "steadyglide", "exact", "burst", "glide" })
        {
            go = mode + W.ElapsedMilliseconds; Thread.Sleep(300); Play(mode); Thread.Sleep(900); go = ""; 
            if (!results.TryTake(out var json, 5000)) { Console.WriteLine($"Edge {mode}: nothing"); continue; }
            using var d = JsonDocument.Parse(json); var s = d.RootElement.GetProperty("s").EnumerateArray().Select(e => (T: e[0].GetDouble(), Y: e[1].GetDouble())).ToList();
            var first = s.FindIndex(p => p.Y != s[0].Y); var last = s.FindLastIndex(p => p.Y != s[^1].Y); if (first < 1) { Console.WriteLine($"Edge {mode}: did not scroll"); continue; }
            var v = new List<double>(); var gaps = new List<double>(); for (var i = first; i <= Math.Min(last + 1, s.Count - 1); i++) { v.Add(s[i].Y - s[i - 1].Y); gaps.Add(s[i].T - s[i - 1].T); }
            double rough = 0; for (var i = 1; i < v.Count; i++) rough += Math.Abs(v[i] - v[i - 1]);
            Console.WriteLine($"Edge {mode,-6} wheel events {d.RootElement.GetProperty("w").GetInt32()}, {s[^1].Y - s[0].Y:0} px, {v.Count} frames (gap median {gaps.Order().ElementAt(gaps.Count / 2):0.0} max {gaps.Max():0.0}), still frames {v.Count(x => x == 0)}, roughness {rough / (2 * v.Max()):0.00} (1 is perfect)");
            Console.WriteLine("   " + string.Join(" ", v.Select(x => $"{x:0}")));
        }
        try { edge!.Kill(true); } catch { }
    }
}
