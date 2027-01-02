using System.Net;
using System.Net.Sockets;
using WinNotch.Core.Drop;
using WinNotch.Peer;

// mac <port> <folder> [file...]          waits for WinNotch, pairs without asking, then sends the files and keeps receiving
// pc <address> <port> <folder> [file...] does the same towards Xotch, then disconnects once <folder> has received a transfer
// With NOTCH_CONTROL set, the mac also plays a short script on the PC's mouse and keyboard when it is allowed to, and
// the pc allows that, prints the input it gets, and sends the pointer back after a click.
// With it set, both also share the clipboard, and send a text of their own when the other side does.
// Both print one line for each thing that happens.
var isMac = args[0] == "mac";
var rest = args[(isMac ? 1 : 2)..];
var (port, folder, files) = (int.Parse(rest[0]), rest[1], rest[2..]);
Directory.CreateDirectory(folder);
var me = new DropDevice(isMac ? "test-mac" : "test-pc", isMac ? "Test Mac" : "Test PC");
var ct = CancellationToken.None;
void Say(string line) { Console.WriteLine(line); Console.Out.Flush(); }

if (isMac)
{
    var listener = new TcpListener(IPAddress.Any, port);
    listener.Start();
    Say("listening");
    DropPeer? peer = null;
    while (true)
    {
        using var client = await listener.AcceptTcpClientAsync();
        try
        {
            var (session, pairing) = await MacSide.AcceptAsync(client.GetStream(), me, peer, pairing: true, ct);
            if (pairing is not null) peer = await PairAsync(pairing) ?? peer;
            if (session is not null) await RunAsync(session, leave: false);
        }
        catch (Exception e) { Say($"ended {e.GetType().Name} {e.Message}"); }
    }
}

using var tcp = new TcpClient();
await tcp.ConnectAsync(args[1], port);
var paired = await PairAsync(await Handshake.PairAsync(tcp.GetStream(), me, ct));
if (paired is null) return 1;
using var second = new TcpClient();
await second.ConnectAsync(args[1], port);
await RunAsync(await Handshake.ConnectAsync(second.GetStream(), me.Id, paired, ct), leave: true);
return 0;

async Task<DropPeer?> PairAsync(Pairing p)
{
    using (p)
    {
        Say($"code {p.Code} {p.Peer.Name}");
        await p.ConfirmAsync();
        var yes = await p.OtherConfirmedAsync(ct);
        Say(yes ? "paired" : "refused");
        return yes ? p.Peer : null;
    }
}

// Types "hi" where the pointer clicks, 300 points in from the left edge, scrolls 150 points below that the way a
// trackpad does, then goes back over that edge.
async Task ControlAsync(DropSession session)
{
    try
    {
        async Task Do(params ControlEvent[] events) { await session.SendInputAsync(events); await Task.Delay(150); }
        await Do(new ControlEvent(ControlKind.Enter, Id: 7, At: 0.5));
        for (var i = 0; i < 30; i++) await session.SendInputAsync(new ControlEvent(ControlKind.Move, X: 10));
        await Do(new ControlEvent(ControlKind.Button, Down: true), new(ControlKind.Button), new(ControlKind.Ping));
        await Task.Delay(500);
        foreach (var scan in new[] { 0x23, 0x17 }) await Do(new ControlEvent(ControlKind.Key, Code: scan, Down: true), new(ControlKind.Key, Code: scan));
        for (var i = 0; i < 60; i++) { await session.SendInputAsync(new ControlEvent(ControlKind.Scroll, Y: -6)); await Task.Delay(8); }
        await Task.Delay(300);
        await Do(new ControlEvent(ControlKind.Move, Y: 150));
        for (var i = 0; i < 60; i++) { await session.SendInputAsync(new ControlEvent(ControlKind.Scroll, Y: -6)); await Task.Delay(8); }
        await Do(new ControlEvent(ControlKind.Move, Y: -150));
        Say("control scrolled");
        await Do(new ControlEvent(ControlKind.Key, Code: 0x2A, Down: true));   // Shift stays down, and the PC has to let go of it
        await Task.Delay(1500);
        await Do(new ControlEvent(ControlKind.Move, X: -290));
        await Do(new ControlEvent(ControlKind.Move, X: -100));
        await Do(new ControlEvent(ControlKind.Move, X: 500));   // too late, so it has to be ignored
        Say("control done");
    }
    catch (DropDisconnectedException) { }
}

async Task RunAsync(SecureChannel channel, bool leave)
{
    using var session = new DropSession(channel, folder);
    var received = new TaskCompletionSource();
    session.Named += name => Say($"connected {name}");
    session.Changed += t =>
    {
        if (t.State is TransferState.Waiting or TransferState.Moving) return;
        Say($"{(t.Incoming ? "received" : "sent")} {t.State} {t.Label} {t.Done} {t.Problem}");
        if (t.Incoming) received.TrySetResult();
    };
    if (Environment.GetEnvironmentVariable("NOTCH_CONTROL") is { Length: > 0 })
    {
        session.Named += _ => session.SayClipboard(true);
        session.ClipboardShared += on => { Say($"clipboard {(on ? "on" : "off")}"); if (on) session.SendClip($"Copied on the {(isMac ? "Mac" : "PC")}"); };
        session.Copied += text => Say($"clip {text}");
        if (isMac) session.Control += m => { Say($"control {m.State} {m.Id} {m.At:0.00}"); if (m.State == "allowed") _ = ControlAsync(session); };
        else session.Named += _ => session.SayControl("allowed");
        uint visit = 0;
        session.Input += events =>
        {
            foreach (var e in events)
            {
                if (e.Kind == ControlKind.Enter) visit = e.Id;
                if (e.Kind == ControlKind.Ping) { session.SayControl("alive", visit); continue; }
                Say($"input {e.Kind} x={e.X} y={e.Y} code={e.Code:X} down={e.Down} right={e.FromRight} at={e.At:0.00}");
                if (e.Kind == ControlKind.Button && !e.Down) session.SayControl("left", visit, 0.5);
            }
        };
    }
    var run = session.RunAsync(me.Name, ct);
    if (files.Length > 0) await session.SendAsync(files);
    if (leave) { await Task.WhenAny(received.Task, run); await Task.Delay(500); return; }
    try { await run; } catch (Exception e) { Say($"ended {e.GetType().Name}"); }
}
