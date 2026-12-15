namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Per-cycle timing configuration.</summary>
public sealed record TimingConstants
{
    /// <summary>Initializes a new instance of the <see cref="TimingConstants"/> class.</summary>
    /// <param name="normalCycleClocks">The duration of an ordinary cycle.</param>
    /// <param name="initCycleClocks">The duration of an initialization cycle.</param>
    public TimingConstants(int normalCycleClocks = 8, int initCycleClocks = 9)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(normalCycleClocks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initCycleClocks);
        NormalCycleClocks = normalCycleClocks;
        InitCycleClocks = initCycleClocks;
    }

    /// <summary>Gets the duration of an ordinary cycle.</summary>
    public int NormalCycleClocks { get; }

    /// <summary>Gets the duration of an initialization cycle.</summary>
    public int InitCycleClocks { get; }
}
