namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>Identyfikatory kart (elementów z gniazdem) z docs/emulation/machine-configurations.md, rewizja 2.</summary>
public static class CardIds
{
    public const string Coprocessor = "coprocessor";
    public const string Cassette = "cassette";
    public const string ExactTiming = "exacttiming";
    public const string Ps2Mouse = "ps2mouse";
    public const string VirtMouse = "virtmouse";
    public const string Cga = "cga";
    public const string Mda = "mda";
    public const string Hercules = "hercules";
    public const string Ega = "ega";
    public const string Vga = "vga";
    public const string AdLib = "adlib";
    public const string SoundBlaster = "sb";
    public const string SoundBlaster16 = "sb16";
    public const string Fdc = "fdc";
    public const string FdcAt = "fdc-at";
    public const string FdcGlaDisk = "fdc-gladisk";
    public const string Hdc = "hdc";
    public const string FdcHdcAt = "fdc-hdc-at";
    public const string Serial = "serial";
    public const string Parallel = "parallel";
    public const string MultiIo = "multiio";
    public const string Ne2000 = "ne2000";

    // Elementy wbudowane w płytę PS/2 (bez gniazda, zawsze obecne; patrz machines/pc/ibm-ps2-*/machine.json, sekcja planar).
    public const string Mcga = "mcga";
    public const string PlanarFdc = "planar-fdc";
    public const string PlanarHdc = "planar-hdc";
    public const string PlanarSerial = "planar-serial";
    public const string PlanarParallel = "planar-parallel";
    public const string PlanarVga = "planar-vga";
    public const string PlanarFdc144 = "planar-fdc-144";
    public const string PlanarHdcAt = "planar-hdc-at";
}
