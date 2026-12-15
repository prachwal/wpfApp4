using Embersail.Core;

namespace Embersail.Cdp1802;

/// <summary>Prepares cycle timing and performs INIT work.</summary>
public sealed class TimingComponent : ICpuComponent
{
    private CpuHost? attachedHost;

    /// <summary>Gets the duration of the requested cycle in clocks.</summary>
    /// <param name="cycle">The machine cycle.</param>
    /// <param name="timing">The timing profile values.</param>
    /// <returns>The cycle duration in clocks.</returns>
    public static int CycleClocks(MachineCycle cycle, TimingConstants timing) =>
        cycle == MachineCycle.Init ? timing.InitCycleClocks : timing.NormalCycleClocks;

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

    /// <summary>Performs INIT work; other cycles are prepared by the scheduler.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
        if (context.Cycle != MachineCycle.Init)
        {
            return;
        }

        state.X = 0;
        state.P = 0;
        state.Registers[0] = 0;
        state.NextCycle = MachineCycle.S0;
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
    }
}
