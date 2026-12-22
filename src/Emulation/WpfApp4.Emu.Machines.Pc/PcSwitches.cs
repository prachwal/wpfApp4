namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Przełącznik SW1 płyty IBM 5150/XT: wartość, którą czyta BIOS.</summary>
public static class PcSwitches
{
    /// <summary>
    /// Bity 4–5: 00 = EGA z własnym option ROM-em (wpf-app PcSwitches.cs:8), 10 = CGA 80x25, 11 = MDA/Hercules;
    /// bit 0: stacja zainstalowana; bit 1: koprocesor 8087; bit 6: druga stacja (B:) (wpf-app PcSwitches.cs:8).
    /// </summary>
    public static byte Sw1(PcHardware hardware, bool egaOptionRom = false)
    {
        int boardMemory = hardware.XtSwitches ? 0x0C : Math.Clamp(hardware.RamKb / 16 - 1, 0, 3) << 2;
        int video = hardware.MdaAdapter || hardware.HerculesAdapter ? 0x30
            : (hardware.EgaAdapter || hardware.McgaAdapter) && egaOptionRom ? 0 : 0x20;
        return (byte)(video | boardMemory | 1 | (hardware.DriveB ? 0x40 : 0) | (hardware.Coprocessor ? 0x02 : 0));
    }

    /// <summary>SW2 płyty 5150 podaje dodatkową pamięć w blokach 32 KiB ponad 64 KiB płyty.</summary>
    public static byte Sw2(PcHardware hardware) => (byte)Math.Clamp((hardware.RamKb - 64) / 32, 0, 18);
}
