namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>I/O handlers: INP 1-7, OUT 1-7, REQ and SEQ.</summary>
public static class IoHandlers
{
    /// <summary>Creates INP: reads a port into D and M(R[X]) without incrementing R[X].</summary>
    /// <param name="port">The port number, from 1 to 7.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Inp(byte port)
    {
        ValidatePort(port);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.D = host.Io.ReadPort(port);
            host.MemoryAccess.Store(ref state, state.X);
            host.ControlFlow.ContinueFetch(ref state);
        };
    }

    /// <summary>Creates OUT: writes M(R[X]) to a port and increments R[X].</summary>
    /// <param name="port">The port number, from 1 to 7.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Out(byte port)
    {
        ValidatePort(port);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            var value = host.MemoryAccess.LoadX(ref state);
            host.Io.WritePort(port, value);
            state.Registers[state.X]++;
            host.ControlFlow.ContinueFetch(ref state);
        };
    }

    /// <summary>REQ: clears the Q latch.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Req(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Io.SetQ(ref state, false);
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SEQ: sets the Q latch.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Seq(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Io.SetQ(ref state, true);
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void ValidatePort(byte port)
    {
        if (port is < 1 or > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port number must be between 1 and 7.");
        }
    }
}
