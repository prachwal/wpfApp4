using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>The debugger of a machine: registers, memory, disassembly and breakpoints, answered by the session.</summary>
public abstract partial class MachineViewModelBase
{
    private CpuMonitorViewModel? _cpuMonitor;

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    /// <summary>CPU workbench shown in place of the screen: the full monitor without the picture.</summary>
    [ObservableProperty]
    public partial bool ShowWorkbench { get; set; }

    partial void OnShowWorkbenchChanged(bool value)
    {
        if (_cpuMonitor is not null)
        {
            _cpuMonitor.IsWideLayout = value;
        }

        OnPropertyChanged(nameof(IsScreenVisible));
        OnPropertyChanged(nameof(IsInlineDebuggerVisible));
        if (value)
        {
            RefreshDebugger();
        }
    }

    /// <summary>The screen is hidden while the CPU workbench is open.</summary>
    public bool IsScreenVisible => !ShowWorkbench;

    /// <summary>False for a machine whose session provides no debug support; hides the monitor instead of throwing.</summary>
    public bool HasDebugger => DebugSession is not null;

    /// <summary>Monitor card visibility: a session with debug support and the panel toggled on.</summary>
    public bool IsDebuggerVisible => HasDebugger && ShowDebugger;

    /// <summary>Inline monitor card is replaced by the full-width workbench when that is open.</summary>
    public bool IsInlineDebuggerVisible => IsDebuggerVisible && !ShowWorkbench;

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

    // The monitor and the workbench both hang off the toggle, so the derived visibility properties notify here once.
    partial void OnShowDebuggerChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDebuggerVisible));
        OnPropertyChanged(nameof(IsInlineDebuggerVisible));
        OnDebuggerVisibilityChanged();
    }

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

    public string DisassembleAt(uint address, int instructionCount, int codeBitness)
    {
        IMachineDebugSession session = RequireDebugSession();
        _ = session.EnsureInitialized();
        return session.DisassembleAt(address, instructionCount, codeBitness);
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

    /// <summary>
    /// Builds this machine's CPU monitor, wired to the debug session: registers, memory, disassembly, breakpoints and
    /// the monitor definition come from <see cref="IMachineDebugSession"/>; register and memory writes and run-to are
    /// offered only when the session reports support, so a read-only session shows a read-only monitor.
    /// </summary>
    protected CpuMonitorViewModel CreateCpuMonitor(
        string title,
        ILocalizationService localizationService,
        string defaultMemoryAddressHex,
        Action stepInstruction,
        Action stepFrame,
        Func<bool>? isAvailable = null,
        Func<bool>? isRunning = null,
        Action? toggleRunPause = null)
    {
        CpuMonitorViewModel monitor = new(
            title: title,
            localizationService: localizationService,
            isAvailable: isAvailable ?? (() => true),
            readRegisters: ReadRegisters,
            readMemory: ReadMemory,
            disassembleAt: DisassembleAt,
            stepInstruction: stepInstruction,
            stepFrame: stepFrame,
            toggleBreakpoint: ToggleBreakpoint,
            clearBreakpoints: ClearBreakpoints,
            getBreakpoints: GetBreakpoints,
            monitorDefinition: () => DebugSession?.MonitorDefinition,
            maximumAddress: MaximumDebugAddress,
            defaultMemoryAddressHex: defaultMemoryAddressHex,
            isRunning: isRunning,
            toggleRunPause: toggleRunPause,
            canWriteMemory: () => DebugSession is { CanWriteMemory: true },
            writeMemory: WriteMemoryToSession,
            canWriteRegisters: () => DebugSession is { CanWriteRegisters: true },
            setRegister: SetRegister,
            canRunTo: () => DebugSession is { CanRunTo: true },
            runTo: address => DebugSession is { CanRunTo: true } session && session.RunTo(address),
            debugTargetSession: DebugSession as IMachineDebugTargetSession)
        {
            IsWideLayout = ShowWorkbench
        };
        _cpuMonitor = monitor;
        return monitor;
    }

    private void WriteMemoryToSession(uint address, byte[] data)
    {
        if (DebugSession is { CanWriteMemory: true } session)
        {
            session.WriteMemory(address, data);
        }
    }

    private IMachineDebugSession RequireDebugSession() =>
        DebugSession ?? throw new InvalidOperationException("The machine has no debugger session.");
}
