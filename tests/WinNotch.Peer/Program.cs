using System.Net;
using System.Net.Sockets;
using WinNotch.Core.Drop;
using WinNotch.Peer;

// mac <port> <folder> [file...]          waits for WinNotch, pairs without asking, then sends the files and keeps receiving
// pc <address> <port> <folder> [file...] does the same towards Xotch, then disconnects once <folder> has received a transfer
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
    var run = session.RunAsync(me.Name, ct);
    if (files.Length > 0) await session.SendAsync(files);
    if (leave) { await Task.WhenAny(received.Task, run); await Task.Delay(500); return; }
    try { await run; } catch (Exception e) { Say($"ended {e.GetType().Name}"); }
}
