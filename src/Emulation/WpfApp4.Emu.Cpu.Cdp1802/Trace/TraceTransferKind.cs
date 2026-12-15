namespace WpfApp4.Emu.Cpu.Cdp1802.Trace;

/// <summary>Direction of a bus transfer recorded in a cycle trace.</summary>
public enum TraceTransferKind
{
    /// <summary>Memory read.</summary>
    Read,

    /// <summary>Memory write.</summary>
    Write,

    /// <summary>I/O port read.</summary>
    PortRead,

    /// <summary>I/O port write.</summary>
    PortWrite,

    /// <summary>DMA input byte from the device.</summary>
    DmaIn,

    /// <summary>DMA output byte to the device.</summary>
    DmaOut,
}
