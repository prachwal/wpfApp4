namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Sink that receives Q output changes from a processor.</summary>
public interface IQOutput
{
    /// <summary>Called whenever the Q latch changes value.</summary>
    /// <param name="value">The new Q level.</param>
    void OnQChanged(bool value);
}
