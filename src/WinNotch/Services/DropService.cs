using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Core.Drop;
using WinNotch.Interop;

namespace WinNotch.Services;

internal enum PairingStep { None, Connecting, Compare, WaitingForMac }

/// <summary>What is saved about the paired Mac, in mac.json.</summary>
internal sealed class SavedMac
{
    public string MyId { get; set; } = Guid.NewGuid().ToString("N");
    public string? Id { get; set; }
    public string Name { get; set; } = "Mac";
    /// <summary>The pairing key, encrypted by Windows so that only this Windows account can read it.</summary>
    public byte[]? Key { get; set; }
    public string? Address { get; set; }
    public int Port { get; set; }
    /// <summary>This Mac may use this PC with its mouse and keyboard. Off until the PC's owner turns it on.</summary>
    public bool MayControl { get; set; }
    /// <summary>Copied text goes to this Mac and comes from it. Off until the PC's owner turns it on.</summary>
    public bool ShareClipboard { get; set; }
}

/// <summary>
/// Keeps a connection to the paired Mac and sends files over it. The PC always connects to the Mac and never listens,
/// so Windows Firewall does not ask. All members and events belong to the UI thread.
/// </summary>
internal sealed class DropService : IDisposable
{
    public const int DefaultPort = 48620;
    private readonly Dispatcher _ui;
    private readonly AwakeService _awake;
    private readonly ControlService _control;
    private readonly JsonStore<SavedMac> _store = new(Path.Combine(Log.Folder, "mac.json"), e => Log.Error("Paired Mac", e));
    private readonly SavedMac _saved;
    private readonly MacFinder _finder;
    private readonly string _folder;
    private DropPeer? _peer;
    private DropSession? _session;
    private CancellationTokenSource? _keep, _pair;
    private TaskCompletionSource _nudge = new();
    private Pairing? _pairing;
    private bool _looking;

    public DropService(Dispatcher ui, AwakeService awake, ControlService control)
    {
        (_ui, _awake, _control) = (ui, awake, control);
        _saved = _store.Load();
        _finder = new(() => ui.BeginInvoke(OnFound));
        _folder = Environment.GetEnvironmentVariable("WINNOTCH_DOWNLOADS") is { Length: > 0 } dir ? dir : Native.DownloadsFolder();
        if (_saved is { Id: { } id, Key: { } key })
            try { _peer = new(id, _saved.Name, ProtectedData.Unprotect(key, null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException e) { Log.Error("Reading the paired Mac's key", e); }   // copied from another PC or account
        control.Told += open => _session?.SayControl(open ? "allowed" : "denied");
        control.Allowed = _peer is not null && _saved.MayControl;
    }

    /// <summary>The paired Mac may use this PC with its mouse and keyboard.</summary>
    public bool MacMayControl
    {
        get => _control.Allowed;
        set
        {
            _saved.MayControl = value && _peer is not null;
            _store.Save(_saved);
            _control.Allowed = _saved.MayControl;
        }
    }

    /// <summary>The owner wants to share the clipboard with the paired Mac.</summary>
    public bool ShareClipboard
    {
        get => _peer is not null && _saved.ShareClipboard;
        set
        {
            if (value == _saved.ShareClipboard) return;
            _saved.ShareClipboard = value && _peer is not null;
            _store.Save(_saved);
            _session?.SayClipboard(ShareClipboard);
            SharingChanged?.Invoke();
        }
    }

    /// <summary>The Mac shares its clipboard too. Xotch before this feature never says so.</summary>
    public bool MacSharesClipboard { get; private set; }
    public event Action? SharingChanged;
    /// <summary>Text that was copied on the Mac.</summary>
    public event Action<string>? Copied;
    public void SendClip(string text) { if (ShareClipboard && MacSharesClipboard) _session?.SendClip(text); }

    /// <summary>Where files arrive.</summary>
    public string Folder => _folder;

    /// <summary>The paired Mac's name, or null when there is none.</summary>
    public string? MacName => _peer is null ? null : _saved.Name;
    public bool Connected => _session is not null;
    /// <summary>The Mac answered that it does not know this PC, so its owner has probably removed it there.</summary>
    public bool MacForgot { get; private set; }
    /// <summary>The transfer to show: the newest one that is still going.</summary>
    public Transfer? Current { get; private set; }
    public IReadOnlyList<FoundMac> Macs => _finder.Macs;
    public PairingStep Step { get; private set; }
    public string? Code { get; private set; }
    public string? PairingProblem { get; private set; }

    public event Action? Changed;
    /// <summary>A transfer moved forward or started. Raised often.</summary>
    public event Action? Progressed;
    public event Action<Transfer>? Ended;

    public void Start()
    {
        NetworkChange.NetworkAddressChanged += OnNetwork;
        Task.Run(() => { try { DropFiles.RemoveLeftovers(_folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Cleaning up", e); } });
        KeepConnected();
    }

    /// <summary>Settings is open, so look for Macs even when none is paired.</summary>
    public void Look(bool on)
    {
        _looking = on;
        if (on || _peer is not null) _finder.Start(); else _finder.Stop();
    }

    private void OnNetwork(object? sender, EventArgs e) => _ui.BeginInvoke(() => { if (_peer is not null || _looking) _finder.Start(); Nudge(); });

    private void OnFound()
    {
        if (_peer is not null && !Connected && Macs.Any(m => m.Id == _peer.Id)) Nudge();
        Changed?.Invoke();
    }

    /// <summary>Try again now instead of when the wait is over.</summary>
    private void Nudge() => _nudge.TrySetResult();

    // ---- Staying connected ----

    private async void KeepConnected()
    {
        _keep?.Cancel();
        _session?.Dispose();
        if (_peer is not { } peer) { if (!_looking) _finder.Stop(); return; }
        var keep = _keep = new CancellationTokenSource();
        var wait = 2;
        while (!keep.IsCancellationRequested)
        {
            _nudge = new();
            _finder.Start();   // in case Windows stopped looking
            if (await RunOnceAsync(peer, keep.Token)) wait = 2;
            if (keep.IsCancellationRequested) return;
            // Quick at first, then once a minute. Finding the Mac on the network or a network change ends the wait early.
            await Task.WhenAny(_nudge.Task, Task.Delay(TimeSpan.FromSeconds(wait), keep.Token));
            wait = Math.Min(wait * 2, 60);
        }
    }

    /// <summary>True when there was a connection, which is over now.</summary>
    private async Task<bool> RunOnceAsync(DropPeer peer, CancellationToken ct)
    {
        var places = Macs.Where(m => m.Id == peer.Id).SelectMany(m => m.Addresses.Select(a => (Address: a, m.Port))).ToList();
        if (_saved.Address is { } last) places.Add((last, _saved.Port));
        foreach (var (address, port) in places.Distinct())
        {
            TcpClient? client = null;
            DropSession? session = null;
            var connected = false;
            try
            {
                client = await DialAsync(address, port, ct);
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(10));
                    session = new(await Handshake.ConnectAsync(client.GetStream(), _saved.MyId, peer, limit.Token), _folder);
                }
                session.Changed += t => _ui.BeginInvoke(() => OnTransfer(t));
                session.Input += events => _control.Receive(session, events);
                session.ClipboardShared += on => _ui.BeginInvoke(() => { if (ct.IsCancellationRequested) return; MacSharesClipboard = on; Changed?.Invoke(); });
                session.Copied += text => _ui.BeginInvoke(() => { if (ShareClipboard && !ct.IsCancellationRequested) Copied?.Invoke(text); });
                session.Forgotten += () => _ui.BeginInvoke(() => { if (_peer == peer) Forget(tell: false); });
                // Only the paired Mac can say hello, so this is when it counts as connected.
                session.Named += name => _ui.BeginInvoke(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    (_session, connected, MacForgot) = (session, true, false);
                    if (_saved.Name != name || _saved.Address != address || _saved.Port != port)
                    {
                        (_saved.Name, _saved.Address, _saved.Port) = (name, address, port);
                        _store.Save(_saved);
                    }
                    session.SayControl(_control.Open ? "allowed" : "denied");
                    session.SayClipboard(ShareClipboard);
                    Changed?.Invoke();
                });
                _ = Task.Delay(TimeSpan.FromSeconds(10), ct).ContinueWith(_ => { if (!connected) session.Dispose(); }, TaskScheduler.FromCurrentSynchronizationContext());
                await session.RunAsync(Environment.MachineName, ct);
            }
            catch (DropRefusedException e) { if (e.Reason == "unpaired" && !MacForgot) { MacForgot = true; Changed?.Invoke(); } }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or CryptographicException) { /* asleep, off, gone, or not our Mac */ }
            catch (Exception e) { Log.Error("Connection to the Mac", e); }
            finally { session?.Dispose(); client?.Dispose(); if (connected) _control.Stop(); }
            await Dispatcher.Yield(DispatcherPriority.Background);   // let what the session already reported arrive first
            if (_session == session && session is not null) { (_session, MacSharesClipboard) = (null, false); Changed?.Invoke(); }
            if (connected || ct.IsCancellationRequested) return connected;
        }
        return false;
    }

    private static async Task<TcpClient> DialAsync(string address, int port, CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            // Windows checks quiet connections itself, so a Mac that went to sleep is noticed without waking this app.
            var s = client.Client;
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 4);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(address, port, limit.Token);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    // ---- Files ----

    public async void Send(IReadOnlyCollection<string> paths)
    {
        if (_session is not { } session || paths.Count == 0) return;
        try { await session.SendAsync(paths); }
        catch (Exception e) { Log.Error("Sending files", e); }
    }

    public void Cancel() { if (Current is { } t) _session?.Cancel(t); }

    private void OnTransfer(Transfer t)
    {
        if (t.State is TransferState.Waiting or TransferState.Moving)
        {
            // While files go both ways, keep showing the one that was there first.
            if (Current is null || Current == t || Current.State > TransferState.Moving) Current = t;
            _awake.ForTransfer = true;   // do not fall asleep halfway
            Progressed?.Invoke();
            return;
        }
        if (Current == t) Current = null;
        if (Current is null) _awake.ForTransfer = false;
        if (t.Problem is { } p) Log.Note($"{(t.Incoming ? "Receiving" : "Sending")} files: {p}");
        Ended?.Invoke(t);
        Progressed?.Invoke();
    }

    // ---- Pairing ----

    public async void Pair(string address, int port)
    {
        _pair?.Cancel();
        var pair = _pair = new CancellationTokenSource();
        var ct = pair.Token;
        Show(PairingStep.Connecting);
        try
        {
            using var client = await DialAsync(address, port, ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            using var pairing = await Handshake.PairAsync(client.GetStream(), new(_saved.MyId, Environment.MachineName), limit.Token);
            _pairing = pairing;
            Code = pairing.Code.Insert(3, " ");
            Show(PairingStep.Compare);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            // The person may press the button on either computer first.
            if (!await pairing.OtherConfirmedAsync(limit.Token)) { Show(PairingStep.None, "It was cancelled on the Mac."); return; }
            await _confirmed.Task.WaitAsync(limit.Token);
            (_saved.Id, _saved.Name, _saved.Address, _saved.Port) = (pairing.Peer.Id, pairing.Peer.Name, address, port);
            _saved.Key = ProtectedData.Protect(pairing.Peer.Key, null, DataProtectionScope.CurrentUser);
            MacMayControl = ShareClipboard = false;   // that was for the Mac before this one
            _store.Save(_saved);
            (_peer, MacForgot) = (pairing.Peer, false);
            Show(PairingStep.None);
            KeepConnected();
        }
        catch (Exception) when (ct.IsCancellationRequested) { if (_pair == pair) Show(PairingStep.None); }
        catch (DropRefusedException) { Show(PairingStep.None, "On the Mac, press Connect a PC in Xotch's settings first."); }
        catch (OperationCanceledException) { Show(PairingStep.None, Step == PairingStep.Connecting ? "That Mac did not answer." : "That took too long. Try again."); }
        catch (Exception e) when (e is IOException or SocketException or DropProtocolException or CryptographicException)
        {
            Show(PairingStep.None, Step == PairingStep.Connecting ? "Could not reach that Mac. Check that both are on the same network." : "The Mac closed the connection. Try again.");
        }
        catch (Exception e) { Log.Error("Pairing", e); Show(PairingStep.None, "Something went wrong. Try again."); }
        finally { if (_pair == pair) (_pairing, Code) = (null, null); }
    }

    private TaskCompletionSource _confirmed = new();

    public async void ConfirmPairing()
    {
        if (Step != PairingStep.Compare || _pairing is not { } p) return;
        Show(PairingStep.WaitingForMac);
        try { await p.ConfirmAsync(); _confirmed.TrySetResult(); }
        catch (IOException) { /* Pair reports it */ }
    }

    public async void CancelPairing()
    {
        var pair = _pair;
        try { if (_pairing is { } p) await p.RefuseAsync(); }
        catch (IOException) { /* it is over either way */ }
        pair?.Cancel();
    }

    private void Show(PairingStep step, string? problem = null)
    {
        if (step == PairingStep.Compare) _confirmed = new();
        (Step, PairingProblem) = (step, problem);
        Changed?.Invoke();
    }

    public void Forget() => Forget(tell: true);

    private async void Forget(bool tell)
    {
        var session = _session;
        (_peer, _saved.Id, _saved.Key, _saved.Address, MacForgot) = (null, null, null, null, false);
        MacMayControl = _saved.ShareClipboard = false;
        _store.Save(_saved);
        SharingChanged?.Invoke();
        if (tell && session is not null)
            try { await session.ForgetAsync().WaitAsync(TimeSpan.FromSeconds(1)); }
            catch (Exception e) when (e is IOException or TimeoutException) { /* the Mac finds out when this PC does not come back */ }
        if (_peer is null) KeepConnected();   // ends the connection
        Changed?.Invoke();
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetwork;
        _pair?.Cancel();
        _keep?.Cancel();
        _session?.Dispose();
        _finder.Dispose();
    }
}
