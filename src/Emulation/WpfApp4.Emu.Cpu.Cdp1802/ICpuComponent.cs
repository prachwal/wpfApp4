using Embersail.Core;

namespace Embersail.Cdp1802;

/// <summary>Lifecycle contract for processor components.</summary>
public interface ICpuComponent
{
    /// <summary>Attaches this component to its owning CPU host.</summary>
    /// <param name="host">The host that provides processor services.</param>
    void Attach(CpuHost host);

    /// <summary>Resets component-local state.</summary>
    void Reset();

    /// <summary>Executes this component's work for the current cycle.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    void ExecuteCycle(ref CpuState state, in CycleContext context);

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    void OnSignal(CpuSignal signal);
}
