namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Klucze kafelków sprzętu IBM PC: w JSON-ie profilu, w /emu/config i w UI Automation.</summary>
public static class PcTileIds
{
    public const string Coprocessor = "coprocessor";
    public const string Com1 = "com1";
    public const string Lpt1 = "lpt1";
    public const string DriveB = "driveb";
    public const string HardDisk = "harddisk";
    public const string Cassette = "cassette";
    public const string AdLib = "adlib";
    public const string SoundBlaster = "sb";
    public const string Covox = "covox";
    public const string Ega = "ega";
    public const string ExactTiming = "exacttiming";
    public const string AtFloppy = "atfdc";

    /// <summary>Mysz PS/2 na porcie pomocniczym 8042 (tylko płyty z 8042: AT i 386); element konfiguracji, nie kafelek starego modelu, więc poza <see cref="All"/>.</summary>
    public const string Ps2Mouse = "ps2mouse";

    /// <summary>Wirtualna mysz absolutna (310h–317h, IRQ 12; tylko płyty AT i 386).</summary>
    public const string VirtMouse = "virtmouse";

    /// <summary>Wszystkie klucze w kolejności kafelków.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Coprocessor, Com1, Lpt1, DriveB, HardDisk, Cassette, AdLib, SoundBlaster, Covox, Ega, ExactTiming, AtFloppy
    ];
}
