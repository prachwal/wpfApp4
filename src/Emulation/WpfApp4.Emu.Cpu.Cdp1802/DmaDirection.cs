namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>DMA direction accepted for the next S2 cycle.</summary>
public enum DmaDirection
{
    /// <summary>No DMA cycle is pending.</summary>
    None,

    /// <summary>DMA input: device byte is written to M(R0).</summary>
    In,

    /// <summary>DMA output: M(R0) is passed to the device.</summary>
    Out,
}
