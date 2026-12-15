using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Services;

/// <summary>The debugger side of a machine session: registers, memory, disassembly and breakpoints.</summary>
public interface IMachineDebugSession
{
    uint MaximumDebugAddress => ushort.MaxValue;

    /// <summary>Builds the machine when it does not exist yet. False when it cannot be built.</summary>
    bool EnsureInitialized();

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();

    byte[] ReadMemory(uint address, int length);

    string DisassembleAt(uint address, int instructionCount);

    string DisassembleAt(uint address, int instructionCount, int codeBitness) =>
        throw new NotSupportedException("This debug session does not support selecting code bitness.");

    /// <summary>Adds the breakpoint, or removes it when present. True when it was added.</summary>
    bool ToggleBreakpoint(uint address);

    void ClearBreakpoints();

    IReadOnlyList<uint> GetBreakpoints();

    /// <summary>Monitor presentation of this machine's CPU; null falls back to a generic single-group render from register snapshots.</summary>
    CpuMonitorDefinition? MonitorDefinition => null;

    /// <summary>Whether <see cref="WriteMemory"/> is supported by this session.</summary>
    bool CanWriteMemory => false;

    /// <summary>Writes machine code or data into the machine's memory.</summary>
    void WriteMemory(uint address, byte[] data) => throw new NotSupportedException("This machine's debug session does not support memory writes.");

    /// <summary>Whether <see cref="SetRegister"/> is supported by this session.</summary>
    bool CanWriteRegisters => false;

    /// <summary>Writes a CPU register by its name from <see cref="CpuRegisterSnapshot"/>.Name.</summary>
    void SetRegister(string name, long value) => throw new NotSupportedException("This machine's debug session does not support register writes.");

    /// <summary>Whether <see cref="RunTo"/> is supported by this session.</summary>
    bool CanRunTo => false;

    /// <summary>Runs the machine until it reaches the address (temporary breakpoint). False when it could not be reached.</summary>
    bool RunTo(uint address) => throw new NotSupportedException("This machine's debug session does not support run-to-address.");
}
