namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Electrical/control input and request levels sampled by a processor.</summary>
public sealed class LinePins
{
    /// <summary>Gets or sets a value indicating whether the WAIT line is at the high level.</summary>
    /// <remarks>RUN requires both <see cref="WaitHigh"/> and <see cref="ClearHigh"/>.</remarks>
    public bool WaitHigh { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the CLEAR line is at the high level.</summary>
    public bool ClearHigh { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether an interrupt is requested.</summary>
    public bool Interrupt { get; set; }

    /// <summary>Gets or sets a value indicating whether a DMA input transfer is requested.</summary>
    public bool DmaIn { get; set; }

    /// <summary>Gets or sets a value indicating whether a DMA output transfer is requested.</summary>
    public bool DmaOut { get; set; }

    /// <summary>Gets or sets a value indicating whether EF1 is asserted.</summary>
    public bool Ef1 { get; set; }

    /// <summary>Gets or sets a value indicating whether EF2 is asserted.</summary>
    public bool Ef2 { get; set; }

    /// <summary>Gets or sets a value indicating whether EF3 is asserted.</summary>
    public bool Ef3 { get; set; }

    /// <summary>Gets or sets a value indicating whether the active-low ME input is asserted.</summary>
    public bool MemoryEnable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether EF4 is asserted.</summary>
    public bool Ef4 { get; set; }
}
