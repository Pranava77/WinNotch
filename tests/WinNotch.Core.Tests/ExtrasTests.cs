using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using WinNotch.Core;
using WinNotch.Core.Drop;
using WinNotch.Core.Phone;
using Xunit;

public class FocusTimerTests
{
    private DateTime _now = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private (Countdown, FocusTimer) New() { var c = new Countdown(() => _now); return (c, new(c, on: true)); }
    private void End(Countdown c) { _now += c.Remaining; c.Tick(); }

    [Fact]
    public void Breaks_start_by_themselves_and_rounds_wait()
    {
        var (c, f) = New();
        var breaks = 0; var seen = new List<CountdownState>(); f.BreakStarted += () => breaks++; c.Changed += () => seen.Add(c.State);
        Assert.Equal(25, c.Duration.TotalMinutes);
        c.Start(); End(c);
        Assert.Equal((FocusPhase.Break, 1, CountdownState.Running, 5.0, 1), (f.Phase, f.Round, c.State, c.Remaining.TotalMinutes, breaks));
        Assert.DoesNotContain(CountdownState.Finished, seen);   // no alarm flashes by
        End(c);
        Assert.Equal((CountdownState.Finished, 2), (c.State, f.NextRound));
        f.StartNextRound();
        Assert.Equal((FocusPhase.Work, 2, CountdownState.Running, 25.0), (f.Phase, f.Round, c.State, c.Remaining.TotalMinutes));
    }

    [Fact]
    public void The_fourth_break_is_long_and_then_it_starts_over()
    {
        var (c, f) = New(); c.Start();
        for (var i = 0; i < 3; i++) { End(c); End(c); f.StartNextRound(); }
        End(c);
        Assert.Equal((FocusPhase.LongBreak, 4, 15.0), (f.Phase, f.Round, c.Remaining.TotalMinutes));
        f.StartNextRound();   // skips the rest of the break
        Assert.Equal((FocusPhase.Work, 1), (f.Phase, f.Round));
    }

    [Fact]
    public void A_plain_timer_is_left_alone()
    {
        var (c, f) = New(); f.On = false;
        Assert.Equal(5, c.Duration.TotalMinutes);
        c.SetDuration(TimeSpan.FromMinutes(7)); c.Start(); f.On = true; f.Choose(FocusTimer.Plans[2]);
        Assert.False(f.On); Assert.Equal(7, c.Duration.TotalMinutes);
        End(c); f.StartNextRound();
        Assert.Equal(CountdownState.Finished, c.State);
    }

    [Fact]
    public void Another_length_or_stopping_goes_back_to_the_first_round()
    {
        var (c, f) = New(); c.Start(); End(c); f.Reset();
        Assert.Equal((FocusPhase.Work, 1, CountdownState.Idle, 25.0), (f.Phase, f.Round, c.State, c.Duration.TotalMinutes));
        f.Choose(FocusTimer.Plans[2]);
        Assert.Equal(50, c.Duration.TotalMinutes);
    }
}

public class LoginCodeTests
{
    [Theory]
    [InlineData("Your WhatsApp code: 123-456\nDon't share this code with others", "123456")]
    [InlineData("G-482913 is your Google verification code.", "482913")]
    [InlineData("482913 is your OTP for login. Valid for 10 minutes.", "482913")]
    [InlineData("Your OTP for txn of Rs. 2500 at STORE on card ending 1234 is 904412. Do not share it.", "904412")]
    [InlineData("Use 7741 as your one-time password", "7741")]
    [InlineData("Discord: your security code is 993 120", "993120")]
    [InlineData("Dein Sicherheitscode / code lautet 55512", "55512")]
    [InlineData("您的验证码是 304958", "304958")]
    public void Finds_the_code(string text, string code) => Assert.Equal(code, LoginCode.Find(text));

    [Theory]
    [InlineData("Lunch at 1230?")]
    [InlineData("Your order 48213 has shipped")]
    [InlineData("Use code SAVE20 for $2000 off")]
    [InlineData("Did you see the code review? It has 3 comments")]
    [InlineData("Call +91 98765 43210 to verify")]
    [InlineData("The postal code 411001 is not served")]
    [InlineData("Verify your invoice no. 20931")]
    public void Leaves_other_numbers_alone(string text) => Assert.Null(LoginCode.Find(text));
}

public class DownloadsTests
{
    private DateTime _now = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly Dictionary<string, long> _disk = [];
    private long? Size(string p) => _disk.TryGetValue(p, out var n) ? n : null;
    private void Measure(Downloads d, double seconds = 1) { _now += TimeSpan.FromSeconds(seconds); d.Measure(Size); }

    [Fact]
    public void Follows_a_chrome_download_to_the_end()
    {
        var d = new Downloads(() => _now); var started = 0; (string, long)? done = null;
        d.Started += _ => started++; d.Finished += (p, n) => done = (p, n);
        _disk["Unconfirmed 12.crdownload"] = 0; d.Touched("Unconfirmed 12.crdownload");
        Assert.Null(d.Current);
        _disk["Unconfirmed 12.crdownload"] = 1000; Measure(d);
        Assert.Null(d.Current!.Name); Assert.Equal(0, d.Current.BytesPerSecond);
        _disk.Remove("Unconfirmed 12.crdownload"); _disk["Film.mkv.crdownload"] = 1000;
        d.Renamed("Unconfirmed 12.crdownload", "Film.mkv.crdownload", Size);
        _disk["Film.mkv.crdownload"] = 3000; Measure(d);
        Assert.Equal(("Film.mkv", 2000.0, 3000L), (d.Current!.Name, d.Current.BytesPerSecond, d.Current.Bytes));
        _disk["Film.mkv"] = 4000; d.Renamed("Film.mkv.crdownload", "Film.mkv", Size);
        Assert.Equal(("Film.mkv", 4000L), done); Assert.False(d.Any); Assert.Equal(1, started);
    }

    [Fact]
    public void Pausing_hides_it_and_resuming_brings_it_back()
    {
        var d = new Downloads(() => _now); _disk["a.zip.part"] = 10; d.Touched("a.zip.part"); Measure(d);
        Assert.NotNull(d.Current);
        for (var i = 0; i < 10; i++) Measure(d);
        Assert.Null(d.Current); Assert.True(d.Any);
        _disk["a.zip.part"] = 20; Measure(d);
        Assert.Equal("a.zip", d.Current!.Name);
    }

    [Fact]
    public void Cancelled_and_ordinary_files_say_nothing()
    {
        var d = new Downloads(() => _now); d.Finished += (_, _) => Assert.Fail("Nothing finished");
        d.Touched("letter.docx"); d.Renamed("a.tmp", "b.txt", Size); Assert.False(d.Any);
        d.Touched("b.crdownload"); d.Deleted("b.crdownload"); Assert.False(d.Any);
        d.Touched("c.crdownload"); Measure(d); Assert.False(d.Any);   // gone before anyone looked
    }
}

public sealed class PhoneServerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phone").FullName;
    private readonly PhoneServer _server;
    private readonly HttpClient _phone = new();
    private readonly List<Transfer> _ended = [];
    private readonly string _page;

    public PhoneServerTests()
    {
        _server = new(_root, "Desk <PC>", IPAddress.Loopback, 0);
        _server.Changed += t => { if (t.State > TransferState.Moving) lock (_ended) _ended.Add(t); };
        _page = _server.AddressOn(IPAddress.Loopback);
    }

    public void Dispose() { _server.Dispose(); _phone.Dispose(); Directory.Delete(_root, true); }

    private Task<HttpResponseMessage> Send(string name, byte[] content) => _phone.PostAsync($"{_page}/file?name={Uri.EscapeDataString(name)}", new ByteArrayContent(content));

    [Fact]
    public async Task The_page_opens_only_with_the_key()
    {
        var opened = 0; _server.Opened += () => opened++;
        Assert.Contains("Send to Desk &lt;PC&gt;", await _phone.GetStringAsync(_page));
        Assert.Equal(1, opened);
        var root = $"http://127.0.0.1:{_server.Port}/";
        foreach (var wrong in new[] { root, root + "0123456789abcdef0123456789abcdef", _page + "/other", _page[..^1] })
            Assert.Equal(HttpStatusCode.NotFound, (await _phone.GetAsync(wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _phone.PostAsync(root + "nokey/file?name=a", new StringContent("x"))).StatusCode);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task Files_arrive_whole_and_never_replace_another()
    {
        var bytes = new byte[3_000_000]; new Random(1).NextBytes(bytes);
        var answers = await Task.WhenAll(Send("Фото 1.jpg", bytes), Send("Фото 1.jpg", bytes), Send("empty.txt", []));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal(["empty.txt", "Фото 1 (2).jpg", "Фото 1.jpg"], Directory.GetFileSystemEntries(_root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_root, "Фото 1 (2).jpg")));
        lock (_ended) Assert.All(_ended, t => Assert.Equal(TransferState.Finished, t.State));
    }

    [Theory, InlineData("../../evil.exe"), InlineData(@"..\..\evil.exe"), InlineData("/etc/evil.exe"), InlineData(@"C:\evil.exe")]
    public async Task A_name_cannot_leave_the_folder(string name)
    {
        await Send(name, [1]);
        Assert.Single(Directory.GetFiles(_root)); Assert.Empty(Directory.GetDirectories(_root));
        Assert.False(File.Exists(Path.Combine(_root, "..", "evil.exe")));
    }

    [Fact]
    public async Task A_file_that_breaks_off_leaves_nothing_behind()
    {
        using (var c = new TcpClient())
        {
            await c.ConnectAsync(IPAddress.Loopback, _server.Port);
            await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"POST {new Uri(_page).AbsolutePath}/file?name=a.bin HTTP/1.1\r\nContent-Length: 1000\r\n\r\nhalf"));
            await Task.Delay(100);
        }
        for (var i = 0; i < 100 && _ended.Count == 0; i++) await Task.Delay(20);
        lock (_ended) Assert.Equal(TransferState.Failed, Assert.Single(_ended).State);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task It_stops_listening()
    {
        _server.Dispose();
        await Assert.ThrowsAsync<HttpRequestException>(() => _phone.GetStringAsync(_page));
    }
}
