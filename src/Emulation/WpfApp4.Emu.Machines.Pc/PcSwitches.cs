namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Przełącznik SW1 płyty IBM 5150/XT: wartość, którą czyta BIOS.</summary>
public static class PcSwitches
{
    /// <summary>
    /// Bity 4–5: 00 = EGA z własnym option ROM-em (wpf-app PcSwitches.cs:8), 10 = CGA 80x25, 11 = MDA/Hercules;
    /// bit 0: stacja zainstalowana; bit 1: koprocesor 8087; bit 6: druga stacja (B:) (wpf-app PcSwitches.cs:8).
    /// </summary>
    public static byte Sw1(PcHardware hardware, bool egaOptionRom = false) =>
        (byte)((hardware.MdaAdapter || hardware.HerculesAdapter ? 0x3D : (hardware.EgaAdapter || hardware.McgaAdapter) && egaOptionRom ? 0x0D : 0x2D) | (hardware.DriveB ? 0x40 : 0) | (hardware.Coprocessor ? 0x02 : 0));
}
