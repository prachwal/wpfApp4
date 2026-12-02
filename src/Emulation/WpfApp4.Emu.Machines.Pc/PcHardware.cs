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
public sealed record PcHardware(bool DriveB = true, int RamKb = 640, bool ExactTiming = false, bool MdaAdapter = false, bool HerculesAdapter = false, bool EgaAdapter = false,
    bool XtIde = false, int XtIdeRomAddress = 0xC8000, bool AdLib = false, bool SoundBlaster = false, bool Covox = false, bool Lpt1 = false, bool GameJoystick = false)
{
    public static PcHardware Full { get; } = new();
}
