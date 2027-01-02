namespace WinNotch.Core;

public enum FocusPhase { Work, Break, LongBreak }

/// <param name="Work">Minutes of work in a round.</param>
/// <param name="LongBreak">Minutes of the break after the last round.</param>
public sealed record FocusPlan(int Work, int Break, int LongBreak);

/// <summary>
/// Rounds of work with breaks between them, on the ordinary countdown. A break starts by itself when the work is done.
/// The next round waits for the person, who may still be making coffee.
/// </summary>
public sealed class FocusTimer
{
    public const int Rounds = 4;
    public static readonly IReadOnlyList<FocusPlan> Plans = [new(15, 3, 10), new(25, 5, 15), new(50, 10, 30)];
    private readonly Countdown _timer;
    private bool _on;

    public FocusTimer(Countdown timer, bool on = false, int workMinutes = 25)
    {
        _timer = timer;
        Plan = Plans.FirstOrDefault(p => p.Work == workMinutes) ?? Plans[1];
        timer.Finished += OnFinished;
        On = on;
    }

    /// <summary>Rounds instead of a plain timer. Cannot change while the countdown is active.</summary>
    public bool On
    {
        get => _on;
        set
        {
            if (value == _on || _timer.IsActive) return;
            _on = value;
            Reset();
        }
    }

    public FocusPlan Plan { get; private set; }
    public FocusPhase Phase { get; private set; }
    /// <summary>1 to <see cref="Rounds"/>. A break belongs to the round before it.</summary>
    public int Round { get; private set; } = 1;
    /// <summary>A break began by itself.</summary>
    public event Action? BreakStarted;

    public int Minutes => Phase switch { FocusPhase.Work => Plan.Work, FocusPhase.Break => Plan.Break, _ => Plan.LongBreak };
    /// <summary>The round that follows the one that is going on.</summary>
    public int NextRound => Round % Rounds + 1;

    public void Choose(FocusPlan plan)
    {
        if (_timer.IsActive) return;
        Plan = plan;
        if (_on) Reset();
    }

    /// <summary>Back to the start of the first round.</summary>
    public void Reset()
    {
        _timer.Reset();
        Set(FocusPhase.Work, 1);
    }

    /// <summary>Starts the next round of work, after a break or instead of the rest of it.</summary>
    public void StartNextRound()
    {
        if (!_on || Phase == FocusPhase.Work) return;
        PrepareNextRound();
        _timer.Start();
    }

    /// <summary>Ends a break and waits with the next round until someone starts it.</summary>
    public void PrepareNextRound()
    {
        if (!_on || Phase == FocusPhase.Work) return;
        _timer.Reset();
        Set(FocusPhase.Work, NextRound);
    }

    private void OnFinished()
    {
        if (!_on || Phase != FocusPhase.Work) return;
        Set(Round == Rounds ? FocusPhase.LongBreak : FocusPhase.Break, Round);
        _timer.Start();
        BreakStarted?.Invoke();
    }

    private void Set(FocusPhase phase, int round)
    {
        (Phase, Round) = (phase, round);
        _timer.SetDuration(TimeSpan.FromMinutes(_on ? Minutes : 5));
    }
}
