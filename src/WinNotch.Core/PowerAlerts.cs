namespace WinNotch.Core;

public readonly record struct PowerState(bool PluggedIn, int? Percent);
public enum PowerAlert { None, PluggedIn, Low, Critical }

public static class PowerAlerts
{
    public const int Low = 20, Critical = 10;

    /// <summary>Alerts on the change between two states, so each one shows once per crossing.</summary>
    public static PowerAlert Between(PowerState? before, PowerState now)
    {
        if (before is not { } b || now.Percent is not { } p) return PowerAlert.None;
        if (now.PluggedIn) return b.PluggedIn ? PowerAlert.None : PowerAlert.PluggedIn;
        var old = b.PluggedIn ? 101 : b.Percent ?? 101;
        return p <= Critical && old > Critical ? PowerAlert.Critical : p <= Low && old > Low ? PowerAlert.Low : PowerAlert.None;
    }
}
