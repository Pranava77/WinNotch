namespace WinNotch.Core;

public enum CountdownState { Idle, Running, Paused, Finished }

/// <summary>
/// A countdown measured against UTC, so it still ends at the right moment after the PC sleeps.
/// It has no timer of its own: the owner calls <see cref="Tick"/>.
/// </summary>
public sealed class Countdown(Func<DateTime>? utcNow = null)
{
    public static readonly TimeSpan Minimum = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(12);

    private readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);
    private DateTime _endsAt;
    private TimeSpan _pausedRemaining;

    public CountdownState State { get; private set; }
    public TimeSpan Duration { get; private set; } = TimeSpan.FromMinutes(5);

    public event Action? Changed;
    public event Action? Finished;

    public TimeSpan Remaining => State switch
    {
        CountdownState.Idle => Duration,
        CountdownState.Paused => _pausedRemaining,
        CountdownState.Running => Max(_endsAt - _now(), TimeSpan.Zero),
        _ => TimeSpan.Zero,
    };

    /// <summary>1 when just started, 0 when finished.</summary>
    public double Fraction => Duration <= TimeSpan.Zero ? 0 : Math.Clamp(Remaining / Duration, 0, 1);

    public bool IsActive => State is CountdownState.Running or CountdownState.Paused;

    /// <summary>Sets the length. Ignored while a countdown is active.</summary>
    public void SetDuration(TimeSpan duration)
    {
        if (IsActive) return;
        Duration = Clamp(duration);
        State = CountdownState.Idle;
        Changed?.Invoke();
    }

    public void Start()
    {
        if (State == CountdownState.Running) return;
        _endsAt = _now() + (State == CountdownState.Paused ? _pausedRemaining : Duration);
        State = CountdownState.Running;
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (State != CountdownState.Running) return;
        _pausedRemaining = Remaining;
        State = CountdownState.Paused;
        Changed?.Invoke();
    }

    /// <summary>Stops the countdown, or dismisses a finished one.</summary>
    public void Reset()
    {
        if (State == CountdownState.Idle) return;
        State = CountdownState.Idle;
        Changed?.Invoke();
    }

    public void Tick()
    {
        if (State != CountdownState.Running) return;
        if (_now() < _endsAt) { Changed?.Invoke(); return; }
        State = CountdownState.Finished;
        Finished?.Invoke();
        // Whoever heard that may have started the next one already, and then this end was never there to be seen.
        if (State == CountdownState.Finished) Changed?.Invoke();
    }

    private static TimeSpan Clamp(TimeSpan t) => t < Minimum ? Minimum : t > Maximum ? Maximum : t;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
