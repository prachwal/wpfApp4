using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>The debugger of a machine: registers, memory, disassembly and breakpoints, answered by the session.</summary>
public abstract partial class MachineViewModelBase
{
    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    /// <summary>The session that answers the debugger; null for a machine without one.</summary>
    protected virtual IMachineDebugSession? DebugSession => null;

    /// <summary>Refreshes the machine's own debugger view model.</summary>
    protected abstract void RefreshDebugger();

    /// <summary>Runs when the debugger is opened or closed. Refreshes it when it is shown.</summary>
    protected virtual void OnDebuggerVisibilityChanged()
    {
        if (ShowDebugger)
        {
            RefreshDebugger();
        }
    }

    partial void OnShowDebuggerChanged(bool value) => OnDebuggerVisibilityChanged();

    public bool IsDebuggerOpen
    {
        get => ShowDebugger;
        set => ShowDebugger = value;
    }

    public uint MaximumDebugAddress => DebugSession?.MaximumDebugAddress ?? ushort.MaxValue;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        IMachineDebugSession session = RequireDebugSession();
        _ = session.EnsureInitialized();
        return session.ReadRegisters();
    }

    /// <summary>True when the machine's processor takes register writes.</summary>
    public bool CanWriteRegisters => DebugSession?.CanWriteRegisters ?? false;

    /// <summary>Writes one register; the debugger shows the new value.</summary>
    /// <exception cref="NotSupportedException">The machine's debugger is read-only.</exception>
    /// <exception cref="ArgumentException">The processor has no such register.</exception>
    public void SetRegister(string name, long value)
    {
        RequireDebugSession().SetRegister(name, value);
        if (ShowDebugger)
        {
            RefreshDebugger();
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        IMachineDebugSession session = RequireDebugSession();
        _ = session.EnsureInitialized();
        return session.ReadMemory(address, length);
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        IMachineDebugSession session = RequireDebugSession();
        _ = session.EnsureInitialized();
        return session.DisassembleAt(address, instructionCount);
    }

    public bool ToggleBreakpoint(uint address)
    {
        bool added = RequireDebugSession().ToggleBreakpoint(address);
        if (ShowDebugger)
        {
            RefreshDebugger();
        }

        return added;
    }

    public void ClearBreakpoints()
    {
        RequireDebugSession().ClearBreakpoints();
        if (ShowDebugger)
        {
            RefreshDebugger();
        }
    }

    public IReadOnlyList<uint> GetBreakpoints() => RequireDebugSession().GetBreakpoints();

    private IMachineDebugSession RequireDebugSession() =>
        DebugSession ?? throw new InvalidOperationException("The machine has no debugger session.");
}
