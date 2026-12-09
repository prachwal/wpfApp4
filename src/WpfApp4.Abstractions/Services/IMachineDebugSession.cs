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

    /// <summary>Adds the breakpoint, or removes it when present. True when it was added.</summary>
    bool ToggleBreakpoint(uint address);

    void ClearBreakpoints();

    IReadOnlyList<uint> GetBreakpoints();
}
