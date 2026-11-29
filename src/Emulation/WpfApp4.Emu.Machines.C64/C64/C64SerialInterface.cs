namespace WpfApp4.Emu.Machines.C64;

/// <summary>Serial interface fitted to the C64. Only the user port variants are wired so far.</summary>
public enum C64SerialInterface
{
    /// <summary>No serial port; the user port pins stay unconnected.</summary>
    None = 0,

    /// <summary>Plain user port serial (RS-232 level converter on the user port).</summary>
    UserPort,

    /// <summary>UP9600 cartridge-style interface: user port plus the PA2-SP1, PB0-SP2 and PB7-CNT2 bridges.</summary>
    Up9600,

    /// <summary>Reserved for SwiftLink (German wiring); behaves like <see cref="None"/> until it is implemented.</summary>
    SwiftLinkDe,

    /// <summary>Reserved for SwiftLink (French wiring); behaves like <see cref="None"/> until it is implemented.</summary>
    SwiftLinkDf,

    /// <summary>Reserved for Turbo232 (German wiring); behaves like <see cref="None"/> until it is implemented.</summary>
    Turbo232De,

    /// <summary>Reserved for Turbo232 (French wiring); behaves like <see cref="None"/> until it is implemented.</summary>
    Turbo232Df,
}
