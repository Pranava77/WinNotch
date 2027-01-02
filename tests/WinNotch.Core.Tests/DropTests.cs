using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinNotch.Core;
using WinNotch.Core.Drop;
using WinNotch.Peer;
using Xunit;

public sealed class DropTests : IDisposable
{
    private static readonly DropDevice Pc = new("pc-1", "Desk PC"), Mac = new("mac-1", "MacBook");
    private readonly string _root = Directory.CreateTempSubdirectory("drop").FullName;
    private readonly CancellationTokenSource _limit = new(TimeSpan.FromSeconds(30));
    private readonly List<IDisposable> _open = [];
    private CancellationToken Ct => _limit.Token;

    public void Dispose() { foreach (var o in _open) o.Dispose(); Directory.Delete(_root, true); }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private async Task<(Stream Pc, Stream Mac)> Wire()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var a = new TcpClient();
        await a.ConnectAsync((IPEndPoint)l.LocalEndpoint, Ct);
        var b = await l.AcceptTcpClientAsync(Ct);
        _open.AddRange([a, b]);
        return (a.GetStream(), b.GetStream());
    }

    private async Task<(DropSession Pc, DropSession Mac)> Sessions()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var (a, b) = await Wire();
        var accept = MacSide.AcceptAsync(b, Mac, new(Pc.Id, Pc.Name, key), false, Ct);
        var pc = new DropSession(await Handshake.ConnectAsync(a, Pc.Id, new(Mac.Id, Mac.Name, key), Ct), Folder("pc"));
        var mac = new DropSession((await accept).Session!, Folder("mac"));
        _open.AddRange([pc, mac]);
        return (pc, mac);
    }

    private static List<Transfer> Ended(DropSession s)
    {
        var list = new List<Transfer>();
        s.Changed += t => { if (t.State > TransferState.Moving) lock (list) list.Add(t); };
        return list;
    }

    private void Run(params DropSession[] sessions) { foreach (var s in sessions) _ = s.RunAsync("x", Ct).ContinueWith(t => t.Exception); }

    private async Task Until(Func<bool> test) { while (!test()) await Task.Delay(10, Ct); }

    [Fact]
    public async Task The_clipboard_travels_both_ways()
    {
        var (pc, mac) = await Sessions();
        string? onPc = null, onMac = null; var shared = false;
        pc.Copied += t => onPc = t; mac.Copied += t => onMac = t; mac.ClipboardShared += on => shared = on;
        Run(pc, mac);
        pc.SayClipboard(true); pc.SendClip("héllo\n👋"); mac.SendClip(new('x', DropSession.MaxClip + 1)); mac.SendClip("back");
        await Until(() => onPc is not null && onMac is not null);
        Assert.Equal(("back", "héllo\n👋", true), (onPc, onMac, shared));
    }

    [Fact]
    public async Task Pairing_shows_the_same_code_and_gives_the_same_key()
    {
        var (a, b) = await Wire();
        var accept = MacSide.AcceptAsync(b, Mac, null, true, Ct);
        using var pc = await Handshake.PairAsync(a, Pc, Ct);
        using var mac = (await accept).Pairing!;
        Assert.Matches("^[0-9]{6}$", pc.Code);
        Assert.Equal(pc.Code, mac.Code);
        Assert.Equal(pc.Peer.Key, mac.Peer.Key);
        Assert.Equal(("MacBook", "Desk PC"), (pc.Peer.Name, mac.Peer.Name));
        await pc.ConfirmAsync(); await mac.RefuseAsync();
        Assert.True(await mac.OtherConfirmedAsync(Ct));
        Assert.False(await pc.OtherConfirmedAsync(Ct));
    }

    [Fact]
    public async Task Someone_in_the_middle_cannot_change_keys_after_committing()
    {
        var (a, b) = await Wire();
        var accept = MacSide.AcceptAsync(b, Mac, null, true, Ct);
        using KeyShare promised = new(), sent = new();
        var said = new Transcript(a);
        await said.SendAsync(new() { Version = 1, Mode = "pair", Id = "x", Name = "x", Commit = promised.Commitment }, Ct);
        await said.ReceiveAsync(Ct);
        await said.SendAsync(new() { PublicKey = sent.PublicKey, Nonce = sent.Nonce }, Ct);
        await Assert.ThrowsAsync<DropProtocolException>(() => accept);
    }

    [Fact]
    public async Task Refuses_strangers()
    {
        var (a, b) = await Wire();
        _ = MacSide.AcceptAsync(b, Mac, null, false, Ct);
        var e = await Assert.ThrowsAsync<DropRefusedException>(() => Handshake.ConnectAsync(a, Pc.Id, new(Mac.Id, "", new byte[32]), Ct));
        Assert.Equal("unpaired", e.Reason);

        (a, b) = await Wire();
        _ = MacSide.AcceptAsync(b, Mac, null, false, Ct);
        e = await Assert.ThrowsAsync<DropRefusedException>(() => Handshake.PairAsync(a, Pc, Ct));
        Assert.Equal("not-pairing", e.Reason);

        // The right ID with the wrong key gets a channel that neither side can read.
        (a, b) = await Wire();
        var accept = MacSide.AcceptAsync(b, Mac, new(Pc.Id, "", new byte[32]), false, Ct);
        using var pc = await Handshake.ConnectAsync(a, Pc.Id, new(Mac.Id, "", RandomNumberGenerator.GetBytes(32)), Ct);
        using var mac = (await accept).Session!;
        await pc.SendAsync(SecureChannel.Message, "{}"u8.ToArray());
        await Assert.ThrowsAsync<AuthenticationTagMismatchException>(() => mac.ReceiveAsync(Ct));
    }

    /// <summary>Xotch checks itself against these same numbers.</summary>
    [Fact]
    public void Keys_match_the_values_that_Xotch_expects()
    {
        byte[] Fill(byte b) => [.. Enumerable.Repeat(b, 32)];
        var (key, pc, mac, code) = Handshake.PairingKeys(Fill(1), Fill(2));
        var (sPc, sMac) = Handshake.SessionKeys(Fill(1), Fill(3), Fill(2));
        Assert.Equal("515EE0A5 C7D0BA84 12E24B36 779A39A4 A1FD8093 676799", string.Join(' ', new[] { key, pc, mac, sPc, sMac }.Select(k => Convert.ToHexString(k.AsSpan(0, 4)))) + " " + code);
    }

    [Fact]
    public async Task Sends_files_and_folders_without_overwriting()
    {
        var (pc, mac) = await Sessions();
        var got = Ended(mac); var sent = Ended(pc);
        Run(pc, mac);
        var big = RandomNumberGenerator.GetBytes(3_000_001);
        var one = Write("src/photo.png", big);
        Write("src/trip/a/día 1.txt", "hola"u8.ToArray());
        Write("src/trip/empty.txt", []);
        await pc.SendAsync([one, Path.Combine(_root, "src/trip")]);
        await pc.SendAsync([one]);
        await Until(() => got.Count == 2);

        Assert.All(sent.Concat(got), t => Assert.Equal(TransferState.Finished, t.State));
        Assert.Equal("2 items", got[0].Label); Assert.Equal("photo.png", got[1].Label);
        var to = Folder("mac");
        Assert.Equal(big, File.ReadAllBytes(Path.Combine(to, "photo.png")));
        Assert.Equal(big, File.ReadAllBytes(Path.Combine(to, "photo (2).png")));
        Assert.Equal(Path.Combine(to, "photo (2).png"), Assert.Single(got[1].Saved));
        Assert.Equal("hola", File.ReadAllText(Path.Combine(to, "trip/a/día 1.txt")));
        Assert.Equal(0, new FileInfo(Path.Combine(to, "trip/empty.txt")).Length);
        Assert.Equal(3, Directory.GetFileSystemEntries(to).Length);   // nothing is left over
    }

    [Fact]
    public async Task Both_can_send_at_the_same_time()
    {
        var (pc, mac) = await Sessions();
        var got = Ended(mac); var back = Ended(pc);
        Run(pc, mac);
        var file = Write("src/big.bin", RandomNumberGenerator.GetBytes(40_000_000));
        await Task.WhenAll(pc.SendAsync([file]), mac.SendAsync([file]), pc.SendAsync([file]), mac.SendAsync([file]));
        await Until(() => got.Count == 4 && back.Count == 4);
        Assert.All(got.Concat(back), t => Assert.Equal(TransferState.Finished, t.State));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Either_side_can_cancel_and_then_send_again(bool sender)
    {
        var (pc, mac) = await Sessions();
        var got = Ended(mac); var sent = Ended(pc);
        var side = sender ? pc : mac;
        var once = 0;
        side.Changed += t => { if (t.State == TransferState.Moving && t.Done > 0 && Interlocked.Exchange(ref once, 1) == 0) side.Cancel(t); };
        Run(pc, mac);
        var huge = Path.Combine(_root, "huge.bin");
        using (var f = File.Create(huge)) f.SetLength(3_000_000_000);
        await pc.SendAsync([huge]);
        await Until(() => got.Count == 1);
        Assert.Equal(TransferState.Cancelled, got[0].State); Assert.Equal(TransferState.Cancelled, sent[0].State);
        Assert.Empty(Directory.GetFileSystemEntries(Folder("mac")));

        await pc.SendAsync([Write("small.txt", "hi"u8.ToArray())]);
        await Until(() => got.Count == 2);
        Assert.Equal(TransferState.Finished, got[1].State);
    }

    [Fact]
    public async Task Losing_the_connection_fails_both_sides_and_cleans_up()
    {
        var (pc, mac) = await Sessions();
        var got = Ended(mac); var sent = Ended(pc);
        mac.Changed += t => { if (t.State == TransferState.Moving && t.Done > 0) pc.Dispose(); };
        Run(pc, mac);
        var huge = Path.Combine(_root, "huge.bin");
        using (var f = File.Create(huge)) f.SetLength(3_000_000_000);
        await pc.SendAsync([huge]);
        await Until(() => got.Count == 1);
        Assert.Equal("The connection was lost.", got[0].Problem); Assert.Equal("The connection was lost.", sent[0].Problem);
        Assert.Empty(Directory.GetFileSystemEntries(Folder("mac")));
    }

    [Fact]
    public async Task Refuses_a_path_that_leads_outside_and_missing_files()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var (a, b) = await Wire();
        var accept = MacSide.AcceptAsync(b, Mac, new(Pc.Id, Pc.Name, key), false, Ct);
        using var evil = await Handshake.ConnectAsync(a, Pc.Id, new(Mac.Id, Mac.Name, key), Ct);
        using var mac = new DropSession((await accept).Session!, Folder("mac"));
        Run(mac);
        await evil.SendAsync(SecureChannel.Message, new DropMessage { Type = "offer", Id = 1, Files = [new("../x.txt", 1)] }.ToBytes());
        Assert.Equal("hello", DropMessage.Parse((await evil.ReceiveAsync(Ct)).Body.Span).Type);
        Assert.Equal("invalid", DropMessage.Parse((await evil.ReceiveAsync(Ct)).Body.Span).Reason);

        var (pc, other) = await Sessions();
        var sent = Ended(pc);
        Run(pc, other);
        await pc.SendAsync([Path.Combine(_root, "gone.txt")]);
        await pc.SendAsync([Folder("nothing")]);
        Assert.Equal(["gone.txt is no longer there.", "That folder is empty."], sent.Select(t => t.Problem));
    }

    [Theory]
    [InlineData("a/b.txt", "a/b.txt"), InlineData("../a", null), InlineData("a/../b", null), InlineData("/etc/x", null), InlineData("a//b", null), InlineData("", null), InlineData(".", null)]
    [InlineData("C:\\Windows\\x", "C__Windows_x"), InlineData("9:41 report?.pdf", "9_41 report_.pdf"), InlineData("con.txt", "_con.txt"), InlineData("NUL", "_NUL"), InlineData("name. ", "name"), InlineData("...", "_")]
    public void Makes_paths_safe(string path, string? safe) => Assert.Equal(safe?.Replace('/', Path.DirectorySeparatorChar), DropFiles.Safe(path));

    [Theory, InlineData(0, "0 KB"), InlineData(1, "1 KB"), InlineData(3_565_158, "3.4 MB"), InlineData(5_368_709_120, "5.00 GB")]
    public void Shows_sizes(long bytes, string text) => Assert.Equal(text, Format.Bytes(bytes));

    [Fact]
    public void A_transfer_shows_before_music_but_after_a_notice()
    {
        Assert.Equal(new NotchView(NotchKind.Transfer, true), Presentation.Choose(new(TransferActive: true, MediaPlaying: true, TimerActive: true)));
        Assert.Equal(NotchKind.Notice, Presentation.Choose(new(TransferActive: true, NoticeActive: true)).Kind);
    }

    [Fact]
    public void Shortens_long_names_and_cleans_computer_names()
    {
        var name = DropFiles.Safe(new string('x', 300) + ".png")!;
        Assert.Equal(200, name.Length); Assert.EndsWith(".png", name);
        Assert.Equal("Sam's Mac", Handshake.CleanName("Sam's\n\u202e Mac")); Assert.Equal("Mac", Handshake.CleanName(" \t"));
    }
}
