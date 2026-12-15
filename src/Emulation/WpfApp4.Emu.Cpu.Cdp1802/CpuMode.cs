namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Hardware mode selected by the CLEAR and WAIT pin levels.</summary>
public enum CpuMode : byte
{
    /// <summary>CLEAR and WAIT are low: memory is loaded through DMA input.</summary>
    Load,

    /// <summary>CLEAR is low and WAIT is high: reset is held until it is released.</summary>
    Reset,

    /// <summary>CLEAR is high and WAIT is low: execution is stopped with its state preserved.</summary>
    Pause,

    /// <summary>CLEAR and WAIT are high: program execution and request arbitration proceed.</summary>
    Run,

    /// <summary>CLEAR and WAIT are low on the 1804AC: RUN with internal ROM and RAM selected.</summary>
    RunRomRam,

    /// <summary>CLEAR and WAIT are high on the 1804AC: RUN with internal RAM selected by ME.</summary>
    RunRamOnly,
}
