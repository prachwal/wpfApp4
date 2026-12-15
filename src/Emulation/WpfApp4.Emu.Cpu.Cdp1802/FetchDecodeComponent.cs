namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Fetches opcodes in S0 and invokes exactly one handler in S1.</summary>
public sealed class FetchDecodeComponent : ICpuComponent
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

    /// <summary>Performs the work of the current machine cycle.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
        switch (context.Cycle)
        {
            case MachineCycle.S0:
                Fetch(ref state);
                break;
            case MachineCycle.S1:
                Execute(ref state, context);
                break;
            default:
                // INIT belongs to TimingComponent, S2/S3 to InterruptDmaComponent.
                break;
        }
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
    }

    private static void Trap(ref CpuState state, ushort address, byte opcode, string model)
    {
        state.Trap = new TrapInfo(model, address, opcode);
        state.NextCycle = MachineCycle.S0;
    }

    private void Fetch(ref CpuState state)
    {
        var runtime = RequireHost();
        var address = state.Registers[state.P];
        var opcode = runtime.Memory.Read(address);
        state.Registers[state.P]++;
        if (state.ExtendedPrefixPending)
        {
            state.ExtendedPrefixPending = false;
            state.ExtendedOpcode = opcode;
            if (runtime.Registry.Extended is null || !runtime.Registry.Extended.IsDefined(opcode))
            {
                Trap(ref state, address, opcode, runtime.ModelName);
                return;
            }

            state.NextCycle = MachineCycle.S1;
            return;
        }

        state.Opcode = opcode;
        state.ExtendedOpcode = 0;
        if (opcode == 0x68 && runtime.Registry.Extended is not null)
        {
            state.ExtendedPrefixPending = true;
            state.NextCycle = MachineCycle.S0;
            return;
        }

        if (!runtime.Registry.IsDefined(opcode))
        {
            Trap(ref state, address, opcode, runtime.ModelName);
            return;
        }

        state.NextCycle = MachineCycle.S1;
    }

    private void Execute(ref CpuState state, in CycleContext context)
    {
        if (state.IsIdle)
        {
            state.NextCycle = MachineCycle.S1;
            return;
        }

        var runtime = RequireHost();
        var handler = state.Opcode == 0x68 && runtime.Registry.Extended is not null
            ? runtime.Registry.Extended.HandlerFor(state.ExtendedOpcode)
            : runtime.Registry.HandlerFor(state.Opcode);
        handler(runtime, ref state, context);
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
