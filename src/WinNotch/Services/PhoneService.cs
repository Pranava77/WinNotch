using System.Net.Sockets;
using System.Windows.Threading;
using WinNotch.Core.Drop;
using WinNotch.Core.Phone;

namespace WinNotch.Services;

/// <summary>
/// Lets a phone on the same network send files, from the moment its owner asks for the code until the phone has been quiet
/// for a while. This is the only thing in WinNotch that listens on the network. All members and events belong to the UI thread.
/// </summary>
internal sealed class PhoneService : IDisposable
{
    private static readonly TimeSpan Unused = TimeSpan.FromMinutes(5);
    private readonly Dispatcher _ui;
    private readonly AwakeService _awake;
    private readonly string _folder;
    private readonly DispatcherTimer _tick;
    private PhoneServer? _server;
    private DateTime _started;

    public PhoneService(Dispatcher ui, AwakeService awake, string folder)
    {
        (_ui, _awake, _folder) = (ui, awake, folder);
        _tick = new(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => Check(), ui);
        _tick.Stop();
    }

    /// <summary>What the code says. Null while nobody can send.</summary>
    public string? Address { get; private set; }
    /// <summary>The phone has opened the page.</summary>
    public bool Seen { get; private set; }
    /// <summary>It has been open for a while and no phone came.</summary>
    public bool Slow => Address is not null && !Seen && DateTime.UtcNow - _started > TimeSpan.FromSeconds(25);
    /// <summary>The code is on the screen for a phone that has yet to come, so the notch stays open for a while.</summary>
    public bool Waiting => Address is not null && !Seen && DateTime.UtcNow - _started < TimeSpan.FromSeconds(90);
    public string? Problem { get; private set; }
    public Transfer? Current { get; private set; }

    public event Action? Changed;
    public event Action? Progressed;
    public event Action<Transfer>? Ended;

    public void Start()
    {
        Stop();
        if (PhoneServer.Addresses() is not [var ip, ..]) { Problem = "This PC is not on a network."; Changed?.Invoke(); return; }
        try
        {
            var server = _server = new PhoneServer(_folder, Environment.MachineName);
            server.Opened += () => _ui.BeginInvoke(() => { if (_server == server && !Seen) { Seen = true; Changed?.Invoke(); } });
            server.Changed += t => _ui.BeginInvoke(() => OnTransfer(t));
            (Address, _started) = (server.AddressOn(ip), DateTime.UtcNow);
            _tick.Start();
        }
        catch (SocketException e) { Log.Error("Waiting for the phone", e); Problem = "Windows did not let WinNotch wait for the phone."; }
        Changed?.Invoke();
    }

    public void Stop()
    {
        Problem = null;
        _tick.Stop();
        if (_server is null) { Changed?.Invoke(); return; }
        _server.Dispose();
        (_server, Address, Seen) = (null, null, false);
        Changed?.Invoke();
    }

    public void Cancel() => _server?.Cancel();

    private void Check()
    {
        if (_server is { } s && s.Idle > Unused) Stop(); else Changed?.Invoke();   // the hint for a slow start may be due
    }

    private void OnTransfer(Transfer t)
    {
        var going = t.State is TransferState.Waiting or TransferState.Moving;
        Current = going ? t : Current == t ? null : Current;
        _awake.ForPhone = Current is not null;
        if (!going) Ended?.Invoke(t);
        Progressed?.Invoke();
    }

    public void Dispose() { _tick.Stop(); _server?.Dispose(); }
}
