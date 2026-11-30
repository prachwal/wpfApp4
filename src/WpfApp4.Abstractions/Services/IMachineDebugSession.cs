namespace WpfApp4.Services;

/// <summary>The debugger side of a machine session: registers, memory, disassembly and breakpoints.</summary>
public interface IMachineDebugSession
{
    /// <summary>Builds the machine when it does not exist yet. False when it cannot be built.</summary>
    bool EnsureInitialized();

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();

    byte[] ReadMemory(ushort address, int length);

    string DisassembleAt(ushort address, int instructionCount);

    /// <summary>Adds the breakpoint, or removes it when present. True when it was added.</summary>
    bool ToggleBreakpoint(ushort address);

    void ClearBreakpoints();

    IReadOnlyList<ushort> GetBreakpoints();
}
