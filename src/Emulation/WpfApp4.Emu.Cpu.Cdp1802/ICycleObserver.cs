namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Observer of machine-cycle boundaries and transfers.</summary>
public interface ICycleObserver
{
    /// <summary>Called when a machine cycle starts.</summary>
    /// <param name="context">The cycle description.</param>
    void OnCycleStart(in CycleContext context);

    /// <summary>Called when a machine cycle has been committed.</summary>
    /// <param name="result">The committed cycle result.</param>
    void OnCycleEnd(in StepResult result);
}
