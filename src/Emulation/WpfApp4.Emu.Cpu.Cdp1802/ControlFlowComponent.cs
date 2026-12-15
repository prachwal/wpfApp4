namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Control-flow services used by opcode handlers.</summary>
public sealed class ControlFlowComponent : ICpuComponent
{
    private CpuHost? attachedHost;

    /// <summary>Gets the attached host, if any.</summary>
    public CpuHost? Host => attachedHost;

    /// <summary>Attaches the component to its owning CPU host.</summary>
    /// <param name="host">The host that provides processor services.</param>
    public void Attach(CpuHost host)
    {
        if (attachedHost is not null)
        {
            throw new InvalidOperationException("The component is already attached to a host.");
        }

        attachedHost = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Resets component-local state.</summary>
    public void Reset()
    {
    }

    /// <summary>Performs no work: control flow is driven by handlers.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
    }

    /// <summary>Schedules the next instruction fetch cycle.</summary>
    /// <param name="state">The processor state.</param>
    public void ContinueFetch(ref CpuState state)
    {
        ArgumentNullException.ThrowIfNull(RequireHost());
        state.NextCycle = MachineCycle.S0;
    }

    /// <summary>Selects the program-counter register.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="register">The register number, from 0 to 15.</param>
    public void SelectP(ref CpuState state, byte register)
    {
        ValidateRegister(register);
        RequireHost();
        state.P = register;
        ContinueFetch(ref state);
    }

    /// <summary>Selects the data-pointer register.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="register">The register number, from 0 to 15.</param>
    public void SelectX(ref CpuState state, byte register)
    {
        ValidateRegister(register);
        RequireHost();
        state.X = register;
        ContinueFetch(ref state);
    }

    /// <summary>Writes the program counter.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="address">The new program counter value.</param>
    public void SetPC(ref CpuState state, ushort address)
    {
        RequireHost();
        state.Registers[state.P] = address;
        ContinueFetch(ref state);
    }

    /// <summary>Replaces the low program-counter byte inside the operand page.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="operand">The low address byte.</param>
    /// <param name="operandAddress">The address the operand was read from.</param>
    public void BranchTo(ref CpuState state, byte operand, ushort operandAddress)
    {
        RequireHost();
        state.Registers[state.P] = (ushort)((operandAddress & 0xFF00) | operand);
        ContinueFetch(ref state);
    }

    /// <summary>Advances the program counter without fetching.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="bytes">The number of bytes to skip.</param>
    public void SkipBytes(ref CpuState state, int bytes)
    {
        RequireHost();
        state.Registers[state.P] = (ushort)(state.Registers[state.P] + bytes);
    }

    /// <summary>Requests another S1 stage of the current instruction.</summary>
    /// <param name="state">The processor state.</param>
    public void RequestSecondStage(ref CpuState state)
    {
        ArgumentNullException.ThrowIfNull(RequireHost());
        state.NextCycle = MachineCycle.S1;
    }

    /// <summary>Enters the idle state, which keeps repeating execution cycles.</summary>
    /// <param name="state">The processor state.</param>
    public void EnterIdle(ref CpuState state)
    {
        ArgumentNullException.ThrowIfNull(RequireHost());
        state.IsIdle = true;
        state.NextCycle = MachineCycle.S1;
    }

    private static void ValidateRegister(byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
