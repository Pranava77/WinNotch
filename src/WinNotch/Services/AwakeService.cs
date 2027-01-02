using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>Keeps the PC awake while someone asks for it or files are moving. Use it from the UI thread, which owns the request.</summary>
internal sealed class AwakeService
{
    private bool _on, _transfer, _phone;

    /// <summary>The person's own switch. It also keeps the screen on, and it is off again after a restart.</summary>
    public bool On { get => _on; set { _on = value; Apply(); Changed?.Invoke(); } }
    /// <summary>Files are on their way. The screen may turn off, but the PC may not sleep.</summary>
    public bool ForTransfer { get => _transfer; set { if (_transfer == value) return; _transfer = value; Apply(); } }
    public bool ForPhone { get => _phone; set { if (_phone == value) return; _phone = value; Apply(); } }
    public event Action? Changed;

    private void Apply()
    {
        const uint untilChanged = 0x80000000, system = 1, display = 2;
        Native.SetThreadExecutionState(untilChanged | (_on ? system | display : _transfer || _phone ? system : 0));
    }
}
