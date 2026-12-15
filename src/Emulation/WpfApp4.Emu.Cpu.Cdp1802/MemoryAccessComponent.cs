namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Memory and register transfer services used by opcode handlers.</summary>
public sealed class MemoryAccessComponent : ICpuComponent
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

    /// <summary>Performs no work: transfers are driven by handlers.</summary>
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

    /// <summary>Reads the byte addressed by R[P] and increments that register.</summary>
    /// <param name="state">The processor state.</param>
    /// <returns>The fetched immediate byte.</returns>
    public byte ReadImmediate(ref CpuState state)
    {
        var memory = RequireHost().Memory;
        var value = memory.Read(state.Registers[state.P]);
        state.Registers[state.P]++;
        return value;
    }

    /// <summary>Reads the byte addressed by the selected register.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The addressed byte.</returns>
    public byte LoadRegister(ref CpuState state, byte register) =>
        RequireHost().Memory.Read(Register(state, register));

    /// <summary>Reads the byte addressed by R[X] without changing the pointer.</summary>
    /// <param name="state">The processor state.</param>
    /// <returns>The addressed byte.</returns>
    public byte LoadX(ref CpuState state) => RequireHost().Memory.Read(state.Registers[state.X]);

    /// <summary>Reads the byte addressed by R[N] and increments that register.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The addressed byte.</returns>
    public byte LoadAndIncrement(ref CpuState state, byte register)
    {
        var value = RequireHost().Memory.Read(Register(state, register));
        state.Registers[register]++;
        return value;
    }

    /// <summary>Reads the byte addressed by R[X] and increments R[X].</summary>
    /// <param name="state">The processor state.</param>
    /// <returns>The addressed byte.</returns>
    public byte LoadXAndIncrement(ref CpuState state)
    {
        var value = RequireHost().Memory.Read(state.Registers[state.X]);
        state.Registers[state.X]++;
        return value;
    }

    /// <summary>Stores D at R[X] and decrements R[X].</summary>
    /// <param name="state">The processor state.</param>
    public void StoreXAndDecrement(ref CpuState state)
    {
        RequireHost().Memory.Write(state.Registers[state.X], state.D);
        state.Registers[state.X]--;
    }

    /// <summary>Increments R[X].</summary>
    /// <param name="state">The processor state.</param>
    public void IncrementX(ref CpuState state)
    {
        ArgumentNullException.ThrowIfNull(RequireHost());
        state.Registers[state.X]++;
    }

    /// <summary>Stores D in the memory addressed by the selected register.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="register">The register number, from 0 to 15.</param>
    public void Store(ref CpuState state, byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }

        RequireHost().Memory.Write(state.Registers[register], state.D);
    }

    private static ushort Register(in CpuState state, byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }

        return state.Registers[register];
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
