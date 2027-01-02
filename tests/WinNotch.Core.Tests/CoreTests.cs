using WinNotch.Core;
using Xunit;

public class CountdownTests
{
    private DateTime _now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private Countdown New() => new(() => _now);

    [Fact]
    public void Runs_down_and_finishes_once()
    {
        var c = New(); var finished = 0; c.Finished += () => finished++;
        c.SetDuration(TimeSpan.FromMinutes(1)); c.Start();
        _now += TimeSpan.FromSeconds(15); c.Tick();
        Assert.Equal(45, c.Remaining.TotalSeconds); Assert.Equal(0.75, c.Fraction, 3);
        _now += TimeSpan.FromHours(3); c.Tick(); c.Tick();   // the PC slept through the end
        Assert.Equal(CountdownState.Finished, c.State); Assert.Equal(1, finished); Assert.Equal(TimeSpan.Zero, c.Remaining);
    }

    [Fact]
    public void Pause_holds_the_remaining_time()
    {
        var c = New(); c.SetDuration(TimeSpan.FromMinutes(2)); c.Start();
        _now += TimeSpan.FromSeconds(30); c.Pause(); _now += TimeSpan.FromMinutes(10); c.Tick();
        Assert.Equal(90, c.Remaining.TotalSeconds);
        c.Start(); _now += TimeSpan.FromSeconds(30);
        Assert.Equal(60, c.Remaining.TotalSeconds);
    }

    [Fact]
    public void Duration_is_clamped_and_locked_while_active()
    {
        var c = New(); c.SetDuration(TimeSpan.Zero); Assert.Equal(Countdown.Minimum, c.Duration);
        c.SetDuration(TimeSpan.FromDays(3)); Assert.Equal(Countdown.Maximum, c.Duration);
        c.Start(); c.SetDuration(TimeSpan.FromMinutes(5)); Assert.Equal(Countdown.Maximum, c.Duration);
    }

    [Fact]
    public void Finished_timer_can_restart_with_the_same_length()
    {
        var c = New(); c.SetDuration(TimeSpan.FromMinutes(1)); c.Start(); _now += TimeSpan.FromMinutes(1); c.Tick();
        c.Start(); Assert.Equal(CountdownState.Running, c.State); Assert.Equal(60, c.Remaining.TotalSeconds);
    }
}

public class PresentationTests
{
    [Fact] public void Fullscreen_beats_everything() =>
        Assert.Equal(NotchKind.Hidden, Presentation.Choose(new(true, true, true, true, true, true, true)).Kind);
    [Fact] public void Expanded_beats_alert() =>
        Assert.Equal(NotchKind.Expanded, Presentation.Choose(new(Expanded: true, TimerFinished: true)).Kind);
    [Fact] public void Music_and_timer_split() =>
        Assert.Equal(new NotchView(NotchKind.Media, true), Presentation.Choose(new(TimerActive: true, MediaPlaying: true)));
    [Fact] public void Timer_alone_uses_the_pill() =>
        Assert.Equal(new NotchView(NotchKind.Timer, false), Presentation.Choose(new(TimerActive: true, OverMaximized: true)));
    [Fact] public void Idle_shrinks_only_over_a_maximized_window()
    {
        Assert.Equal(NotchKind.Idle, Presentation.Choose(new()).Kind);
        Assert.Equal(NotchKind.Sliver, Presentation.Choose(new(OverMaximized: true)).Kind);
    }
    [Fact] public void A_message_shows_over_everything_but_an_alarm()
    {
        Assert.Equal(NotchKind.Message, Presentation.Choose(new(MessageActive: true, NoticeActive: true, MediaPlaying: true)).Kind);
        Assert.Equal(NotchKind.Alert, Presentation.Choose(new(MessageActive: true, TimerFinished: true)).Kind);
    }
    [Fact] public void A_download_gives_way_to_music()
    {
        Assert.Equal(NotchKind.Media, Presentation.Choose(new(DownloadActive: true, MediaPlaying: true)).Kind);
        Assert.Equal(new NotchView(NotchKind.Download, true), Presentation.Choose(new(DownloadActive: true, TimerActive: true, OverMaximized: true)));
    }
    [Fact] public void Every_kind_has_a_size()
    {
        foreach (var k in Enum.GetValues<NotchKind>()) Assert.True(Presentation.SizeOf(k).Width > 0);
    }
}

public class WindowCoverTests
{
    private static readonly PixelRect Main = new(0, 0, 1920, 1080);
    private static readonly PixelRect Right = new(1920, 0, 3840, 1080);

    [Fact] public void Borderless_window_filling_the_monitor_is_fullscreen() =>
        Assert.Equal(Cover.Fullscreen, WindowCover.Classify("Game", Main, Main, false, false));
    [Fact] public void Browser_f11_that_stays_maximized_is_fullscreen() =>
        Assert.Equal(Cover.Fullscreen, WindowCover.Classify("Chrome_WidgetWin_1", Main, Main, true, false));
    [Fact] public void Maximized_with_taskbar_is_maximized() =>
        Assert.Equal(Cover.Maximized, WindowCover.Classify("Notepad", new(-8, -8, 1928, 1040), Main, true, true));
    [Fact] public void Maximized_with_hidden_taskbar_is_not_fullscreen() =>
        Assert.Equal(Cover.Maximized, WindowCover.Classify("Notepad", new(-8, -8, 1928, 1088), Main, true, true));
    [Fact] public void Maximized_on_the_other_monitor_does_not_count() =>
        Assert.Equal(Cover.None, WindowCover.Classify("Notepad", new(1912, -8, 3848, 1040), Main, true, true));
    [Fact] public void Fullscreen_on_the_other_monitor_does_not_count() =>
        Assert.Equal(Cover.None, WindowCover.Classify("Game", Right, Main, false, false));
    [Theory, InlineData("#32769"), InlineData("Progman"), InlineData("WorkerW")]
    public void Desktop_is_not_fullscreen(string cls) =>
        Assert.Equal(Cover.None, WindowCover.Classify(cls, Main, Main, false, false));
}

public class ClipboardHistoryTests
{
    private static ClipEntry T(string s, long bytes = 1) => new(ClipKind.Text, s, s, s, bytes);

    [Fact]
    public void Newest_first_without_duplicates()
    {
        var h = new ClipboardHistory(); h.Add(T("a")); h.Add(T("b")); h.Add(T("a"));
        Assert.Equal(["a", "b"], h.Items.Select(i => i.Key));
    }

    [Fact]
    public void Limited_by_count_and_bytes()
    {
        var h = new ClipboardHistory(3, 10); foreach (var s in "abcd") h.Add(T(s.ToString()));
        Assert.Equal(3, h.Items.Count);
        h.Add(T("big", 9)); Assert.Equal(["big", "d"], h.Items.Select(i => i.Key));
        h.Add(T("huge", 11)); Assert.Equal("big", h.Items[0].Key);
    }
}

public class StoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    private string P(string n) => Path.Combine(_dir, "sub", n);

    [Fact]
    public void Settings_round_trip()
    {
        var s = new JsonStore<Settings>(P("s.json"));
        s.Save(new Settings { Style = NotchStyle.Island, Display = @"\\.\DISPLAY2", ShowClock = false });
        var r = s.Load(); Assert.Equal(NotchStyle.Island, r.Style); Assert.Equal(@"\\.\DISPLAY2", r.Display); Assert.False(r.ShowClock);
    }

    [Fact]
    public void Damaged_file_gives_defaults_and_reports()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub")); File.WriteAllText(P("s.json"), "{ nope");
        Exception? seen = null;
        Assert.True(new JsonStore<Settings>(P("s.json"), e => seen = e).Load().ExpandOnHover); Assert.NotNull(seen);
    }

    [Fact]
    public void Shelf_persists_ignores_case_duplicates_and_caps()
    {
        var store = new JsonStore<List<string>>(P("shelf.json")); var shelf = new Shelf(store);
        shelf.Add([@"C:\a.txt", @"c:\A.TXT", "", @"C:\b.txt"]); shelf.Remove(@"C:\B.txt");
        Assert.Equal([@"C:\a.txt"], new Shelf(store).Paths);
        shelf.Add(Enumerable.Range(0, 99).Select(i => $@"C:\{i}")); Assert.Equal(Shelf.Capacity, shelf.Paths.Count);
    }
}

public class FormatAndSpringTests
{
    [Theory, InlineData(300, "5:00"), InlineData(299.2, "5:00"), InlineData(0.1, "0:01"), InlineData(0, "0:00"), InlineData(3661, "1:01:01")]
    public void Remaining_rounds_up(double s, string e) => Assert.Equal(e, Format.Remaining(TimeSpan.FromSeconds(s)));
    [Theory, InlineData(0, "0"), InlineData(55, "55"), InlineData(60, "1 h"), InlineData(65, "1:05"), InlineData(720, "12 h")]
    public void Ruler_marks(int m, string e) => Assert.Equal(e, Format.Mark(m));
    [Fact] public void Position_rounds_down() => Assert.Equal("1:05", Format.Position(TimeSpan.FromSeconds(65.9)));
    [Fact] public void Preview_collapses_and_cuts()
    {
        Assert.Equal("a b c", Format.Preview("  a\r\n\t b  c "));
        Assert.Equal("abc…", Format.Preview("abcdef", 3));
    }
    [Theory, InlineData(0.7), InlineData(1)]
    public void Spring_is_exact_at_both_ends_and_continuous(double d)
    {
        Assert.Equal(0, Spring.Value(0, d)); Assert.Equal(1, Spring.Value(1, d)); Assert.Equal(1, Spring.Value(0.9999, d), 2);
        var peak = Enumerable.Range(0, 101).Max(i => Spring.Value(i / 100.0, d));
        Assert.True(d < 1 ? peak is > 1 and < 1.1 : peak <= 1.0001);
    }
}
