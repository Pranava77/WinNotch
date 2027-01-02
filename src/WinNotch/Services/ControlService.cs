using System.Windows.Threading;
using Microsoft.Win32;
using WinNotch.Core.Drop;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>
/// Plays the paired Mac's mouse and keyboard on this PC, once its owner allowed that. Anything done with the PC's own
/// mouse or keyboard takes control back. Input has a thread of its own, so a busy notch cannot make the pointer stutter.
/// </summary>
internal sealed class ControlService : IDisposable
{
    /// <summary>How far the PC's own mouse has to move to take control back. A bump of the desk is less.</summary>
    private const double Bump = 40;
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(3);

    private readonly Dispatcher _ui, _input;
    private readonly DispatcherTimer _silence;
    private readonly HashSet<int> _keys = [], _buttons = [];
    private Input.Watch? _watch;
    private ControlPointer? _pointer;   // null while the Mac is not controlling this PC
    private ControlWheel _wheel = new();
    private ControlGlide _glide = new();
    private readonly Ticker _ticker;
    private bool _gliding;
    private DropSession? _from;
    private uint _id;
    private long _heard, _moved;
    private double _bumped;
    private bool _allowed, _locked;

    public ControlService(Dispatcher ui)
    {
        _ui = ui;
        var ready = new TaskCompletionSource<Dispatcher>();
        new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "Mac control", Priority = ThreadPriority.AboveNormal }.Start();
        _input = ready.Task.Result;
        _ticker = new(ControlGlide.Tick, () => _input.BeginInvoke(DispatcherPriority.Send, () => { if (_gliding && !Glide(_glide.Next(Now))) End("blocked"); }));
        _silence = new(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => { if (Environment.TickCount64 - _heard > Silence.TotalMilliseconds) End(null); }, _input);
        _silence.Stop();
        SystemEvents.SessionSwitch += OnSession;
    }

    // ---- For the UI thread ----

    /// <summary>The owner's switch.</summary>
    public bool Allowed { get => _allowed; set { _allowed = value; Update(); } }
    /// <summary>The Mac is controlling this PC now.</summary>
    public bool Active { get; private set; }
    public event Action? Changed;
    /// <summary>What to tell the Mac: whether it may control this PC.</summary>
    public event Action<bool>? Told;
    public bool Open => _allowed && !_locked;

    private void OnSession(object? sender, SessionSwitchEventArgs e) => _ui.BeginInvoke(() =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) _locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect) _locked = false;
        else return;
        Update();
    });

    private void Update()
    {
        if (!Open) Stop();
        Told?.Invoke(Open);
    }

    /// <summary>Lets go of everything, for example because the connection ended.</summary>
    public void Stop() => _input.BeginInvoke(() => End(null));

    // ---- From the connection's thread ----

    public void Receive(DropSession session, List<ControlEvent> events)
    {
        if (Open) _input.BeginInvoke(DispatcherPriority.Send, () => { foreach (var e in events) Play(session, e); });
    }

    // ---- The input thread ----

    private void Play(DropSession session, ControlEvent e)
    {
        if (e.Kind == ControlKind.Enter) { if (Open) Begin(session, e); return; }
        if (_pointer is not { } pointer || session != _from) return;
        _heard = Environment.TickCount64;
        var ok = true;
        switch (e.Kind)
        {
            case ControlKind.Move:
                if (pointer.Move(e.X, e.Y, _buttons.Count > 0)) { End("left", pointer.At); return; }
                // What is left of a scroll belongs to the window it began in.
                if (_gliding && Input.LeavesWindow(pointer.X, pointer.Y)) ok = Glide(_glide.Finish());
                ok = ok && Input.MoveTo(pointer.X, pointer.Y);
                break;
            case ControlKind.Button when e.Code <= 4:
                if (e.Down) _buttons.Add(e.Code); else if (!_buttons.Remove(e.Code)) break;
                ok = Glide(_glide.Finish()) && Input.Button(e.Code, e.Down);
                break;
            case ControlKind.Scroll:
                // A mouse with a wheel sends full steps, and each of those is one movement.
                if (!_gliding && e.X % ControlWheel.Step == 0 && e.Y % ControlWheel.Step == 0) { ok = Scroll(e.X, e.Y); break; }
                _glide.Add(e.X, e.Y, Now);
                if (!_gliding) { _gliding = true; _ticker.Start(); }
                break;
            case ControlKind.Key when e.Code is > 0 and <= 0xFF or > 0xE000 and <= 0xE0FF:
                // A held key repeats, and each repeat is another press.
                if (e.Down) _keys.Add(e.Code); else if (!_keys.Remove(e.Code)) break;
                ok = Input.Key(e.Code, e.Down);
                break;
            case ControlKind.Leave: End(null); return;
            case ControlKind.Ping: session.SayControl("alive", _id); break;
        }
        if (!ok) End("blocked");
    }

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private bool Glide((int Right, int Up) by)
    {
        if (_gliding && !_glide.Moving) { _gliding = false; _ticker.Stop(); }
        return by is (0, 0) || Scroll(by.Right, by.Up);
    }

    private bool Scroll(int right, int up)
    {
        var exact = Input.ScrollsExactly();
        (right, up) = _wheel.Add(right, up, exact);
        return Input.Scroll(right, up, exact);
    }

    private void Begin(DropSession session, ControlEvent e)
    {
        End(null);
        var screens = DisplayInfo.All().Select(d => new ControlScreen(d.Monitor, d.Scale)).ToList();
        (_from, _id, _bumped) = (session, e.Id, 0);
        _heard = Environment.TickCount64;
        if (screens.Count == 0) { session.SayControl("blocked", e.Id); return; }
        _watch = new(OnOwnMouse, () => Later("taken"));
        // Without the watch the PC's own mouse could not take control back, so then there is no control.
        if (!_watch.Works) { _watch.Dispose(); _watch = null; session.SayControl("blocked", e.Id); return; }
        _pointer = new(screens, e.FromRight, e.At);
        (_wheel, _glide) = (new(), new());
        _silence.Start();
        if (!Input.MoveTo(_pointer.X, _pointer.Y)) { End("blocked"); return; }
        Show(true);
    }

    private void OnOwnMouse(int x, int y)
    {
        if (_pointer is not { } p) return;
        if (Environment.TickCount64 - _moved > 500) _bumped = 0;
        _moved = Environment.TickCount64;
        _bumped += Math.Sqrt(Math.Pow(x - p.X, 2) + Math.Pow(y - p.Y, 2));
        p.Put(x, y);
        if (_bumped > Bump) Later("taken");
    }

    /// <summary>Not at once, because Windows is waiting for the answer to its hook.</summary>
    private void Later(string why)
    {
        var id = _id;
        _input.BeginInvoke(DispatcherPriority.Send, () => { if (id == _id) End(why); });
    }

    private void End(string? why, double? at = null)
    {
        if (_pointer is null) return;
        _pointer = null;
        _silence.Stop();
        _ticker.Stop();
        _gliding = false;
        _watch?.Dispose();
        _watch = null;
        foreach (var k in _keys) Input.Key(k, down: false);
        foreach (var b in _buttons) Input.Button(b, down: false);
        _keys.Clear();
        _buttons.Clear();
        if (why is not null) _from?.SayControl(why, _id, at);
        _from = null;
        Show(false);
    }

    private void Show(bool active) => _ui.BeginInvoke(() => { if (Active == active) return; Active = active; Changed?.Invoke(); });

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSession;
        _input.Invoke(() => End(null), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1));
        _ticker.Dispose();
        _input.BeginInvokeShutdown(DispatcherPriority.Normal);
    }
}
