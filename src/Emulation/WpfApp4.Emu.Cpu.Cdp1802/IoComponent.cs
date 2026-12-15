using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Port and Q services used by I/O handlers.</summary>
public sealed class IoComponent : ICpuComponent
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
    /// <remarks>No local state is held; the method satisfies the lifecycle contract.</remarks>
    public void Reset()
    {
    }

    /// <summary>Performs no work: port transfers are driven by handlers.</summary>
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

    /// <summary>Reads one of the seven I/O ports.</summary>
    /// <param name="port">The port number, from 1 to 7.</param>
    /// <returns>The byte read from the port.</returns>
    public byte ReadPort(byte port) => RequireIo(port).In(port);

    /// <summary>Writes one of the seven I/O ports.</summary>
    /// <param name="port">The port number, from 1 to 7.</param>
    /// <param name="value">The byte to write.</param>
    public void WritePort(byte port, byte value) => RequireIo(port).Out(port, value);

    /// <summary>Sets the Q latch and notifies the host output sink.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="value">The new Q level.</param>
    public void SetQ(ref CpuState state, bool value)
    {
        var host = RequireHost();
        if (state.Q == value)
        {
            return;
        }

        state.Q = value;
        host.QOutput?.OnQChanged(value);
    }

    private IPortBus RequireIo(byte port)
    {
        if (port is < 1 or > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port number must be between 1 and 7.");
        }

        var host = RequireHost();
        return host.IoBus ?? throw new InvalidOperationException("No I/O bus is connected.");
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
