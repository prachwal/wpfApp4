
namespace WpfApp4.Emu.Machines.Options;

public sealed class EmulationOptions
{
    public string RomDirectory { get; set; } = "roms";
    /// <summary>Katalog lokalnych obrazów nośników; podkatalogi odpowiadają maszynom (np. images/ibm-pc-5150).</summary>
    public string ImageDirectory { get; set; } = "images";
    public string ProfilesDirectory { get; set; } = "machines";
    /// <summary>Katalog profili użytkownika (konfiguracje płyta + karty); presety wbudowane są w podkatalogach <c>machines/configurations</c>.</summary>
    public string ConfigurationsDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "configurations");
    public string CpmDiskDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp", "cpm-drive");
    public string? KayproRomPath { get; set; }
    public string? Trs80RomPath { get; set; }
    public string Atari800OsRomPath { get; set; } = "atari800/atari800-os-b-ntsc.rom";
    public string Atari800XlOsRomPath { get; set; } = "atari800xl/altirraos-xl.rom";
    public string Atari800XlBasicRomPath { get; set; } = "atari800xl/altirra-basic.rom";
    /// <summary>Obraz ATR Atari 800: D1:; ścieżka względna jest liczona od images/atari-800.</summary>
    public string? Atari800DiskImagePath { get; set; }
    public bool Atari800DiskImageWritable { get; set; }
    /// <summary>Obraz ATR Atari 800XL: D1:; ścieżka względna jest liczona od images/atari-800xl.</summary>
    public string? Atari800XlDiskImagePath { get; set; }
    public bool Atari800XlDiskImageWritable { get; set; }
    public string? Apple1AciRomPath { get; set; }
    public string? Apple1BasicRomPath { get; set; }
    public string Apple1Firmware { get; set; } = "Woz";
    public string? Apple1MonitorRomPath { get; set; }
    public string? Apple1KrusaderRomPath { get; set; }
    /// <summary>Obraz dysku Kaypro; ścieżka względna jest liczona od katalogu obrazów (Emulation:ImageDirectory).</summary>
    public string? KayproDiskImagePath { get; set; }
    public bool KayproDiskImageWritable { get; set; }
    public bool Kaypro4Model { get; set; }
    public string? KayproParallelPrinterPath { get; set; }
    /// <summary>Obraz dyskietki wkładany do napędu A: IBM PC przy starcie (rozmiar wskazuje format: 160K…1.44M); ścieżka względna jest liczona od katalogu obrazów.</summary>
    public string? PcFloppyAImagePath { get; set; }
    public bool PcFloppyAImageWritable { get; set; }
    /// <summary>Użyj kontrolera FDC zgodnego z AT, z gęstymi formatami i rejestrem szybkości 3F7h.</summary>
    public bool PcAtCompatibleFloppyController { get; set; }
    /// <summary>BIOS IBM PC 5150 użytkownika; może to być obraz GLaBIOS 8 KiB, komplet ROM-ów IBM 40 KiB albo zrzut 64 KiB.</summary>
    public string? PcBiosPath { get; set; }
    /// <summary>BIOS 64 KiB IBM PC/AT 5170 provided locally by the user; no proprietary image is bundled.</summary>
    public string? PcAtBiosPath { get; set; }
    /// <summary>Katalog pliku CMOS płyty AT (cmos-ibm-pc-5170.bin); pusty = %LOCALAPPDATA%\WpfApp. Testy wskazują katalog tymczasowy.</summary>
    public string? PcAtCmosDirectory { get; set; }
    /// <summary>Option ROM GLaTICK AT 2x0 dla 8088/8086. Domyślnie glatick/glatick-at-2x0.rom w katalogu ROM-ów.</summary>
    public string? PcRtcRomPath { get; set; }
    /// <summary>Option ROM EGA (nagłówek 55 AA, maksymalnie 32 KiB) mapowany pod C0000h; BIOS wykonuje jego procedurę inicjalizacji.</summary>
    public string? PcEgaBiosPath { get; set; }
    /// <summary>Option ROM karty VGA (Bochs LGPL VGABIOS 0.8a, 38400 B = C0000h–C95FFh) pod C0000h; względem roms/. Ładowany tylko, gdy karta VGA jest w konfiguracji i plik istnieje. Domyślnie pusty: BIOS wymaga kodu 386 (patrz docs/emulation/pc-vga.md).</summary>
    public string? PcVgaBiosPath { get; set; }
    /// <summary>Option ROM MCGA płyty PS/2 (tools/mcgabios) pod C0000h; względem roms/, domyślnie ibm-mcga/mcgabios-8086.bin. Ładowany tylko, gdy MCGA jest w konfiguracji i plik istnieje.</summary>
    public string? PcMcgaBiosPath { get; set; }
    /// <summary>Option ROM karty XT-IDE (dysk twardy IBM PC); domyślnie xt-ide/xtide-universal-bios-xt-300h.rom. Bez pliku maszyna nie ma dysku twardego.</summary>
    public string? PcXtIdeRomPath { get; set; }
    /// <summary>Połączony obraz Waterloo SuperPET 6809, adresy A000–BFFF, C000–DFFF i E000–FFFF (24 KiB).</summary>
    public string? SuperPetWaterlooRomPath { get; set; }
    /// <summary>Obraz dysku twardego C: wkładany przy starcie IBM PC (geometria CHS wynika z rozmiaru pliku); ścieżka względna jest liczona od katalogu obrazów.</summary>
    public string? PcHardDiskImagePath { get; set; }
    public bool PcHardDiskImageWritable { get; set; }
    /// <summary>Drugi dysk twardy (D:) AT 5170; musi istnieć. Zapis włączany osobno.</summary>
    public string? PcHardDisk2ImagePath { get; set; }
    public bool PcHardDisk2ImageWritable { get; set; }
    /// <summary>Opcjonalny, własny obraz 32 KiB ROM IBM Cassette BASIC, mapowany pod F6000h.</summary>
    public string? PcBasicRomPath { get; set; }
    /// <summary>Plik, do którego trafia wydruk z LPT1 IBM PC (dopisywany bajt po bajcie); puste = wydruk jest odrzucany.</summary>
    public string? PcPrinterOutputPath { get; set; }
    /// <summary>Jawne wymuszenie czasów 8088 (true) lub 8086 (false) w IBM PC; null (domyślnie) = procesor z konfiguracji/płyty.</summary>
    public bool? PcCpu8088 { get; set; }
    /// <summary>Kolejka prefetch 8088/8086 w IBM PC: null = domyślnie z płyty (<c>timing.exactPrefetch</c>); true/false wymusza.</summary>
    public bool? PcExactTiming { get; set; }
    /// <summary>Koprocesor 8087 w IBM PC (domyślnie jest).</summary>
    public bool PcCoprocessor { get; set; } = true;
    public bool KayproSectorReadDiagnosticRom { get; set; }
    /// <summary>DEPRECATED: true wymusza dawne, uproszczone układy VIC/CIA C64; domyślnie PAL i NTSC używają układów cyklowych.</summary>
    public bool C64LegacyChips { get; set; }
    /// <summary>C64 drive implementation; HLE remains the default.</summary>
    public DiskEmulationMode C64DiskMode { get; set; } = DiskEmulationMode.Hle;
    /// <summary>Local 1541 DOS ROM path; relative paths are resolved under the configured ROM directory.</summary>
    public string C64DriveRomPath { get; set; } = "commodore-1541/1541-dos-901229-03.rom";
    /// <summary>ROM-y Amstrad CPC; względne ścieżki są liczone od Emulation:RomDirectory.</summary>
    public string Cpc464RomPath { get; set; } = "amstrad-cpc/cpc464.rom";
    public string Cpc664RomPath { get; set; } = "amstrad-cpc/cpc664.rom";
    public string Cpc6128RomPath { get; set; } = "amstrad-cpc/cpc6128.rom";
    public string CpcAmsdosRomPath { get; set; } = "amstrad-cpc/amsdos.rom";
    /// <summary>Stacja DDI-1 w CPC 464 (parametr profilu <c>ddi1</c> ją nadpisuje).</summary>
    public bool CpcDdi1 { get; set; }
    /// <summary>Liczba napędów CPC 6128 / DDI-1: 1 (A:) albo 2 (A: i B:); parametr profilu <c>drives</c> ją nadpisuje.</summary>
    public int CpcDrives { get; set; } = 1;
    /// <summary>Obraz DSK włożony do A: przy starcie CPC z napędem (opcjonalny; względny – od images/amstrad-cpc).</summary>
    public string? CpcDiskImagePath { get; set; }
    public bool CpcDiskImageWritable { get; set; }
    /// <summary>BIOS MSX1: <c>cbios</c> (C-BIOS, wolny) albo <c>cf3300</c> (National CF-3300); parametr profilu <c>bios</c> ją nadpisuje.</summary>
    public string MsxBios { get; set; } = "cbios";
    /// <summary>Interfejs dyskowy CF-3300 (WD2793, napęd A:); parametr profilu <c>disk</c> ją nadpisuje.</summary>
    public bool MsxDisk { get; set; }
    /// <summary>Obraz dyskietki w A: przy starcie MSX z CF-3300; względny – od images/msx.</summary>
    public string? MsxDiskImagePath { get; set; }
    public bool MsxDiskImageWritable { get; set; }
    /// <summary>Kartridż w slocie 1 przy starcie MSX; względny – od images/msx (sufiks <c>?mapper=</c> nie jest obsługiwany przez wyszukiwanie pliku).</summary>
    public string? MsxCartridgePath { get; set; }
}
