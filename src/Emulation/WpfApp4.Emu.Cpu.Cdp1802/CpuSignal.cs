namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Signals delivered to attached components.</summary>
public enum CpuSignal
{
    /// <summary>No signal.</summary>
    None,

    /// <summary>The processor was reset.</summary>
    Reset,

    /// <summary>The processor entered the paused state.</summary>
    Pause,

    /// <summary>The processor left the paused state.</summary>
    Resume,

    /// <summary>An unsupported opcode was trapped.</summary>
    Trap,
}
