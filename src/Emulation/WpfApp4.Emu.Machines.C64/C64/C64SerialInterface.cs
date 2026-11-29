namespace WpfApp4.Emu.Machines.C64;

/// <summary>Serial interface fitted to the C64. Only the user port variants are wired so far.</summary>
public enum C64SerialInterface
{
    /// <summary>No interface; no serial device is created.</summary>
    None = 0,

    /// <summary>Adapter or modem on the user port (default).</summary>
    UserPort,

    /// <summary>User port wiring of the UP9600 with the PA2-SP1, PB0-SP2 and PB7-CNT2 bridges.</summary>
    Up9600,

    /// <summary>SwiftLink at $DE00 (I/O1), NMI. Not implemented yet; behaves like <see cref="None"/>.</summary>
    SwiftLinkDe,

    /// <summary>SwiftLink at $DF00 (I/O2), NMI. Not implemented yet; behaves like <see cref="None"/>.</summary>
    SwiftLinkDf,

    /// <summary>Turbo232 at $DE00 (I/O1), NMI. Not implemented yet; behaves like <see cref="None"/>.</summary>
    Turbo232De,

    /// <summary>Turbo232 at $DF00 (I/O2), NMI. Not implemented yet; behaves like <see cref="None"/>.</summary>
    Turbo232Df,
}
