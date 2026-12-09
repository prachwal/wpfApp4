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
