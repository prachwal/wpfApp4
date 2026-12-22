using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Które elementy ma komputer IBM PC/XT (jądro). BIOS wykrywa je przy starcie.</summary>
/// <param name="DriveB">Druga stacja dyskietek (B:).</param>
/// <param name="RamKb">Pamięć konwencjonalna w KiB (16–640).</param>
/// <param name="ExactTiming">Dokładny model kolejki prefetch 8088 zamiast szybkiego modelu CPU.</param>
/// <param name="MdaAdapter">Karta MDA (B0000h, porty 3B0h–3BFh) zamiast CGA.</param>
/// <param name="HerculesAdapter">Karta Hercules (MDA + grafika 720x348, bank pod B0000h, port 3BFh) zamiast CGA.</param>
/// <param name="EgaAdapter">Karta EGA (A0000h–BFFFFh, porty 3C0h–3CFh, 3D4h/3D5h, 3DAh) zamiast CGA; option ROM w C0000h opcjonalny.</param>
/// <param name="XtIde">Karta XT-IDE (porty 300h–30Eh i 506h, dysk C:). Jej option ROM jest opcjonalny.</param>
/// <param name="XtIdeRomAddress">Okno option ROM-u XT-IDE (zworka „rom” w PcCards.Hdc): 8 KiB od C8000h do E0000h.</param>
/// <param name="AdLib">Karta AdLib (OPL2 pod 388h). Karta Sound Blaster ma już własny OPL2, więc nie łączy się z tym znacznikiem.</param>
/// <param name="SoundBlaster">Sound Blaster 2.0 (220h, IRQ 7, DMA 1); zawiera AdLib.</param>
/// <param name="Covox">Covox Speech Thing na LPT1 (378h); tworzy też LPT1, bo zatrzask danych Covoxa jest na porcie LPT1.</param>
/// <param name="Lpt1">Port równoległy LPT1 (378h, IRQ 7).</param>
/// <param name="GameJoystick">Port gier (201h).</param>
/// <param name="Com1">Karta szeregowa COM1 (UART 8250 pod 3F8h, IRQ 4) z łączem <c>ISerialMachinePort</c>.</param>
/// <param name="SerialMouse">Mysz Microsoft na porcie szeregowym (COM1 lub COM2); zastępuje łącze hosta na tym porcie.</param>
/// <param name="LptPrinter">Drukarka na LPT1 (wymaga <see cref="Lpt1"/>, nie łączy się z Covoxem).</param>
/// <param name="Cassette">Magnetofon na złączu DIN: silnik na PB3 portu 61h, dane na PC4 i wyjście z kanału 2 PIT.</param>
/// <param name="VgaAdapter">Karta VGA zamiast EGA (wymaga <see cref="EgaAdapter"/>): DAC 3C6h–3C9h, tryby 13h i 12h; option ROM VGA pod C0000h.</param>
/// <param name="AtCompatibleFdc">Kontroler dyskietek z rejestrem szybkości 3F7h (jak w AT i PS/2); bez niego jak w IBM PC/XT (tylko 3F2h–3F5h).</param>
/// <param name="Floppy35720">Stacje 3,5″ 720 KB (80 ścieżek, format <c>IbmPcAt</c>) zamiast 5,25″ 360 KB; PS/2 Model 25/30.</param>
/// <param name="Coprocessor">Koprocesor 8087 (ESC przez CPU, bit 1 przełącznika SW1); INT jest połączone z bramką NMI portu A0h.</param>
/// <param name="McgaAdapter">Video subsystem of the PS/2 Model 25/30 (MCGA: A0000h and B8000h, ports 3C6h-3C9h and 3D4h-3DFh) instead of CGA; excludes EGA, VGA, MDA and Hercules. Option ROM at C0000h optional.</param>
/// <param name="Com2">Druga karta szeregowa COM2 (domyślnie UART 8250 pod 2F8h, IRQ 3).</param>
/// <param name="Com2Jumpers">Port i IRQ drugiego portu szeregowego (zworki); null = 2F8h, IRQ 3.</param>
/// <param name="SerialMouseOnCom2">Gdy true, mysz Microsoft podpięta jest do COM2 zamiast COM1.</param>
/// <param name="VirtMouse">Wirtualna mysz absolutna pod portami 310h–317h (bez IRQ na XT; sterownik DOS odpytuje przez INT 1Ch).</param>
/// <param name="Is8088">Procesor ma 8-bitową magistralę danych 8088. PS/2 Model 25/30 używa 16-bitowego 8086.</param>
public sealed record PcHardware(bool DriveB = true, int RamKb = 640, bool ExactTiming = false, bool MdaAdapter = false, bool HerculesAdapter = false, bool EgaAdapter = false,
    bool XtIde = false, int XtIdeRomAddress = 0xC8000, bool AdLib = false, bool SoundBlaster = false, bool Covox = false, bool Lpt1 = false, bool GameJoystick = false,
    bool Com1 = false, bool SerialMouse = false, bool LptPrinter = false, bool Cassette = false, bool VgaAdapter = false,
    bool AtCompatibleFdc = false, bool Floppy35720 = false, bool Coprocessor = false, bool McgaAdapter = false,
    SoundBlasterConfig? SoundBlasterJumpers = null, PcPortConfig? Com1Jumpers = null, PcPortConfig? Lpt1Jumpers = null,
    bool Com2 = false, PcPortConfig? Com2Jumpers = null, bool SerialMouseOnCom2 = false, bool VirtMouse = false, BoardTiming? Timing = null, bool Is8088 = true, bool XtSwitches = false,
    bool Ps2Planar = false)
{
    public static PcHardware Full { get; } = new();
}

/// <summary>Sound Blaster jumpers as fitted on the card (SB 2.0 manual: base 220h or 240h, IRQ 2/3/5/7, 8-bit DMA 0/1/3). IRQ 2 is wired to IRQ 9 on an AT (the cascade line).</summary>
public sealed record SoundBlasterConfig(int BasePort = 0x220, int Irq = 7, int Dma = 1,
    SoundBlasterModel Model = SoundBlasterModel.Sb2, int Dma16 = 5);

/// <summary>Base I/O port and IRQ jumper settings for a serial (COM1–COM4) or parallel (LPT1–LPT2) port.</summary>
public sealed record PcPortConfig(int BasePort, int Irq);
