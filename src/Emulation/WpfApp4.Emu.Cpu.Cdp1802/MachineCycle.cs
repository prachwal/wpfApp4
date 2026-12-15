namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>States of the processor's machine-cycle sequencer.</summary>
public enum MachineCycle : byte
{
    /// <summary>Initialization cycle.</summary>
    Init,

    /// <summary>Instruction fetch cycle.</summary>
    S0,

    /// <summary>Instruction execution cycle.</summary>
    S1,

    /// <summary>Direct memory access cycle.</summary>
    S2,

    /// <summary>Interrupt cycle.</summary>
    S3,

    /// <summary>Memory load cycle performed while CLEAR and WAIT are low.</summary>
    Load,

    /// <summary>No cycle is scheduled; the scheduler uses it as a commit sentinel.</summary>
    None,
}
