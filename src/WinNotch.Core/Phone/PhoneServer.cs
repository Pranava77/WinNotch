using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinNotch.Core.Drop;

namespace WinNotch.Core.Phone;

/// <summary>
/// A small web page for the phone that scanned the code, which sends files to this PC over the local network. It only exists
/// while it is wanted. The address holds a random key, and without it the server says nothing but "not found".
/// It can receive and nothing else: there is no way to list, read or overwrite anything on this PC.
/// Events are raised on background threads.
/// </summary>
public sealed class PhoneServer : IDisposable
{
    public const int PreferredPort = 48621;
    private const int MaxHead = 16 * 1024, MaxConnections = 16;
    private readonly string _folder, _key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _room = new(MaxConnections), _saving = new(1);
    private readonly string _computer;
    private long _used = Environment.TickCount64;
    private CancellationTokenSource? _current;

    /// <param name="folder">Where the files go.</param>
    /// <param name="computer">The name on the page.</param>
    public PhoneServer(string folder, string computer, IPAddress? only = null, int port = PreferredPort)
    {
        (_folder, _computer) = (folder, computer);
        try { _listener = new(only ?? IPAddress.Any, port) { ExclusiveAddressUse = OperatingSystem.IsWindows() }; _listener.Start(); }
        catch (SocketException) { _listener = new(only ?? IPAddress.Any, 0); _listener.Start(); }   // taken by another program
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string AddressOn(IPAddress ip) => $"http://{ip}:{Port}/{_key}";
    /// <summary>How long the phone has been quiet.</summary>
    public TimeSpan Idle => _current is not null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _used));

    /// <summary>The phone opened the page.</summary>
    public event Action? Opened;
    public event Action<Transfer>? Changed;

    /// <summary>Stops the file that is arriving.</summary>
    public void Cancel() { try { _current?.Cancel(); } catch (ObjectDisposedException) { /* it has just ended */ } }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                if (!_room.Wait(0)) { client.Dispose(); continue; }
                _ = Task.Run(async () =>
                {
                    try { using (client) await TalkAsync(client).ConfigureAwait(false); }
                    catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { /* the phone went away */ }
                    finally { _room.Release(); }
                });
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { /* stopped */ }
    }

    private async Task TalkAsync(TcpClient client)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var buffer = new byte[MaxHead];
        int have = 0, end;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            while ((end = buffer.AsSpan(0, have).IndexOf("\r\n\r\n"u8)) < 0)
            {
                if (have == buffer.Length) { await SayAsync(stream, "431 Request Header Fields Too Large").ConfigureAwait(false); return; }
                var n = await stream.ReadAsync(buffer.AsMemory(have), limit.Token).ConfigureAwait(false);
                if (n == 0) return;
                have += n;
            }
        }
        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) { await SayAsync(stream, "400 Bad Request").ConfigureAwait(false); return; }
        var (method, target) = (first[0], first[1]);
        var query = target.IndexOf('?');
        var path = query < 0 ? target : target[..query];
        var parts = path.Trim('/').Split('/');
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[0]), Encoding.ASCII.GetBytes(_key))) { await SayAsync(stream, "404 Not Found").ConfigureAwait(false); return; }
        Interlocked.Exchange(ref _used, Environment.TickCount64);

        if (method == "GET" && parts.Length == 1)
        {
            await SayAsync(stream, "200 OK", PhonePage.For(_computer, _key), "text/html; charset=utf-8").ConfigureAwait(false);
            Opened?.Invoke();
        }
        else if (method == "POST" && parts is [_, "file"] && query >= 0)
        {
            string? Header(string name) => lines.Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim();
            if (!long.TryParse(Header("Content-Length"), out var size) || size < 0) { await SayAsync(stream, "411 Length Required").ConfigureAwait(false); return; }
            var name = target[(query + 1)..].Split('&').FirstOrDefault(p => p.StartsWith("name=", StringComparison.Ordinal))?[5..] ?? "";
            await ReceiveAsync(stream, Uri.UnescapeDataString(name), size, buffer.AsMemory(end + 4, have - end - 4)).ConfigureAwait(false);
        }
        else await SayAsync(stream, "404 Not Found").ConfigureAwait(false);
    }

    private async Task ReceiveAsync(NetworkStream stream, string asked, long size, ReadOnlyMemory<byte> start)
    {
        // A slash in a name would be a folder, and a phone only sends single files.
        if (DropFiles.Safe(asked.Replace('/', '_').Replace('\\', '_')) is not { } name) { await SayAsync(stream, "400 Bad Request").ConfigureAwait(false); return; }
        await _saving.WaitAsync(_stop.Token).ConfigureAwait(false);
        var t = new Transfer(incoming: true, [new(name, size)]);
        string? staging = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _current = stop;
        var answer = "500 Internal Server Error";
        try
        {
            staging = DropFiles.CreateStaging(_folder);
            if (DropFiles.FreeSpace(staging) - 100_000_000 < size) { answer = "507 Insufficient Storage"; throw new IOException("There is not enough free space."); }
            t.State = TransferState.Moving;
            Changed?.Invoke(t);
            var part = Path.Combine(staging, name);
            await using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous))
            {
                var early = start[..(int)Math.Min(start.Length, size)];
                await file.WriteAsync(early, stop.Token).ConfigureAwait(false);
                t.Done = early.Length;
                var buffer = new byte[128 * 1024];
                var shown = 0L;
                while (t.Done < size)
                {
                    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    quiet.CancelAfter(TimeSpan.FromSeconds(30));
                    int n;
                    try { n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, size - t.Done)), quiet.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { n = 0; }
                    if (n == 0) throw new IOException("The phone stopped sending.");
                    await file.WriteAsync(buffer.AsMemory(0, n), stop.Token).ConfigureAwait(false);
                    t.Done += n;
                    if (Environment.TickCount64 - shown < 100) continue;
                    shown = Environment.TickCount64;
                    Changed?.Invoke(t);
                }
            }
            var to = DropFiles.Unused(Path.Combine(_folder, name));
            File.Move(part, to);
            t.Saved = [to];
            t.State = TransferState.Finished;
            answer = "200 OK";
        }
        catch (OperationCanceledException) { t.State = TransferState.Cancelled; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SocketException) { (t.State, t.Problem) = (TransferState.Failed, e.Message); }
        finally
        {
            try { if (staging is not null) Directory.Delete(staging, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* removed at the next start */ }
            _current = null;
            Interlocked.Exchange(ref _used, Environment.TickCount64);
            _saving.Release();
        }
        Changed?.Invoke(t);
        await SayAsync(stream, answer).ConfigureAwait(false);
    }

    private static async Task SayAsync(NetworkStream stream, string status, string body = "", string type = "text/plain")
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n" +
            "Referrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n\r\n";
        await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(head), .. bytes]).ConfigureAwait(false);
    }

    /// <summary>This PC's addresses on the home network, the likeliest first.</summary>
    public static List<IPAddress> Addresses()
    {
        static int Rank(NetworkInterface n)
        {
            string[] imaginary = ["virtual", "vmware", "hyper-v", "vethernet", "wsl", "vpn", "tap-", "wintun", "wireguard", "tailscale", "bluetooth"];
            if (imaginary.Any(w => n.Description.Contains(w, StringComparison.OrdinalIgnoreCase) || n.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) return 3;
            return n.NetworkInterfaceType switch { NetworkInterfaceType.Wireless80211 => 0, NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => 1, _ => 2 };
        }
        return [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => (Rank: Rank(n), Ip: n.GetIPProperties()))
            .OrderBy(n => n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) ? 0 : 1).ThenBy(n => n.Rank)
            .SelectMany(n => n.Ip.UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is not [169, 254, ..])];
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
