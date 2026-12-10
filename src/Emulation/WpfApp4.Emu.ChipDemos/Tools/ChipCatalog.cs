using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.Atari800.Chips;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.ChipDemos.Tools;

public sealed record ChipCatalogEntry(string Id, string Name, string Group, long ClockHz, Func<IDevice> Create, Func<IDevice, ChipBus> Bus, IReadOnlyList<RegisterInfo> Registers, Func<IDevice, bool>? Irq = null);

/// <summary>Układy z testerem rejestrów. Etap 1 (T13.04): timery i porty; etap 3a (T13.13): rodzina IBM PC z demonstracjami.</summary>
public static class ChipCatalog
{
    private static readonly RegisterInfo[] PicRegisters = [new("ICW1/OCW2", 0, RegisterAccess.WriteOnly), new("IMR", 1, RegisterAccess.ReadWrite, 0xFF, true)];
    private static readonly RegisterInfo[] DmaRegisters = [new("ADR0", 0, RegisterAccess.ReadWrite), new("CNT0", 1, RegisterAccess.ReadWrite), new("ADR2", 4, RegisterAccess.ReadWrite), new("CNT2", 5, RegisterAccess.ReadWrite), new("STATUS", 8, RegisterAccess.ReadOnly), new("MASK", 0xA, RegisterAccess.WriteOnly), new("MODE", 0xB, RegisterAccess.WriteOnly)];
    private static readonly RegisterInfo[] UartRegisters = [new("RBR/THR", 0, RegisterAccess.ReadWrite), new("IER", 1, RegisterAccess.ReadWrite, 0x0F, true), new("IIR", 2, RegisterAccess.ReadOnly), new("LCR", 3, RegisterAccess.ReadWrite, 0xFF, true), new("MCR", 4, RegisterAccess.ReadWrite, 0x1F, true), new("LSR", 5, RegisterAccess.ReadOnly), new("MSR", 6, RegisterAccess.ReadOnly), new("SCR", 7, RegisterAccess.ReadWrite, 0xFF, true)];
    private static readonly RegisterInfo[] KbcRegisters = [new("DATA", 0, RegisterAccess.ReadWrite), new("STATUS", 4, RegisterAccess.ReadOnly)];
    private static readonly RegisterInfo[] CmosRegisters = [new("INDEX", 0, RegisterAccess.WriteOnly), new("DATA", 1, RegisterAccess.ReadWrite)];
    private static readonly RegisterInfo[] FdcRegisters = [new("DOR", 2, RegisterAccess.WriteOnly), new("MSR", 4, RegisterAccess.ReadOnly), new("DATA", 5, RegisterAccess.ReadWrite), new("DIR", 7, RegisterAccess.ReadOnly)];
    private static readonly RegisterInfo[] CrtcRegisters = [new("AR", 0, RegisterAccess.WriteOnly), new("DATA", 1, RegisterAccess.ReadWrite)];
    private static readonly RegisterInfo[] CovoxRegisters = [new("DAC", 0, RegisterAccess.WriteOnly)];
    private static readonly RegisterInfo[] AyRegisters = Enumerable.Range(0, 16).Select(static offset => new RegisterInfo($"R{offset:X2}", offset, RegisterAccess.ReadWrite)).ToArray();
    private static readonly RegisterInfo[] OplRegisters = [new("ADDR/STATUS", 0, RegisterAccess.WriteOnly), new("DATA", 1, RegisterAccess.WriteOnly)];
    // Atari 800 (T13.12): zapisy są WriteOnly, bo układ nie zwraca wartości zapisanych; odczyt daje stan wejść lub 0xFF.
    // SKCTL (zapis) nie ma wpisu: ma ten sam adres co SKSTAT (odczyt), a tester sprawdza jeden kierunek na adres.
    private static readonly RegisterInfo[] AnticRegisters = [new("DMACTL", 0, RegisterAccess.WriteOnly), new("CHACTL", 1, RegisterAccess.WriteOnly), new("DLISTL", 2, RegisterAccess.WriteOnly), new("DLISTH", 3, RegisterAccess.WriteOnly), new("CHBASE", 9, RegisterAccess.WriteOnly), new("WSYNC", 0xA, RegisterAccess.Strobe), new("VCOUNT", 0xB, RegisterAccess.ReadOnly), new("NMIEN", 0xE, RegisterAccess.WriteOnly), new("NMIST", 0xF, RegisterAccess.ReadOnly)];
    private static readonly RegisterInfo[] GtiaRegisters = [new("TRIG0", 0x10, RegisterAccess.ReadOnly), new("PAL", 0x14, RegisterAccess.ReadOnly), new("COLPF0", 0x16, RegisterAccess.WriteOnly), new("COLBK", 0x1A, RegisterAccess.WriteOnly), new("PRIOR", 0x1B, RegisterAccess.WriteOnly), new("CONSOL", 0x1F, RegisterAccess.ReadOnly)];
    private static readonly RegisterInfo[] PokeyRegisters = [new("AUDF1", 0, RegisterAccess.WriteOnly), new("AUDC1", 1, RegisterAccess.WriteOnly), new("AUDF2", 2, RegisterAccess.WriteOnly), new("AUDC2", 3, RegisterAccess.WriteOnly), new("AUDCTL", 8, RegisterAccess.WriteOnly), new("KBCODE", 9, RegisterAccess.ReadOnly), new("RANDOM", 0xA, RegisterAccess.ReadOnly), new("IRQST", 0xE, RegisterAccess.ReadOnly), new("SKSTAT", 0xF, RegisterAccess.ReadOnly)];
    private static readonly RegisterInfo[] SbRegisters = [new("RESET", 6, RegisterAccess.WriteOnly), new("READ", 0xA, RegisterAccess.ReadOnly), new("WRITE/STATUS", 0xC, RegisterAccess.ReadOnly)];

    private static readonly RegisterInfo[] CiaRegisters = [new("PRA",0,RegisterAccess.ReadWrite),new("PRB",1,RegisterAccess.ReadWrite),new("DDRA",2,RegisterAccess.ReadWrite,0xFF,true),new("DDRB",3,RegisterAccess.ReadWrite,0xFF,true),new("TALO",4,RegisterAccess.ReadWrite),new("TAHI",5,RegisterAccess.ReadWrite),new("TBLO",6,RegisterAccess.ReadWrite),new("TBHI",7,RegisterAccess.ReadWrite),new("TOD10",8,RegisterAccess.ReadWrite),new("TODSEC",9,RegisterAccess.ReadWrite),new("TODMIN",10,RegisterAccess.ReadWrite),new("TODHR",11,RegisterAccess.ReadWrite),new("SDR",12,RegisterAccess.ReadWrite),new("ICR",13,RegisterAccess.Strobe),new("CRA",14,RegisterAccess.ReadWrite),new("CRB",15,RegisterAccess.ReadWrite)];
    private static readonly RegisterInfo[] VicRegisters = Enumerable.Range(0, 0x2F).Select(static offset => new RegisterInfo($"D{offset:X2}", offset, offset is 0x19 or 0x1A or 0x1E or 0x1F ? RegisterAccess.Strobe : RegisterAccess.ReadWrite, offset is >= 0x20 and <= 0x2E ? (byte)0x0F : (byte)0xFF, offset <= 0x10 || offset is 0x15 or 0x17 or >= 0x1B and <= 0x1D || offset is >= 0x20 and <= 0x2E)).ToArray();
    // 6581/8580: $00–$18 tylko do zapisu, $19–$1C (POTX, POTY, OSC3, ENV3) tylko do odczytu.
    private static readonly RegisterInfo[] SidRegisters = Enumerable.Range(0, 0x1D).Select(static offset => new RegisterInfo($"D{offset:X2}", offset, offset <= 0x18 ? RegisterAccess.WriteOnly : RegisterAccess.ReadOnly)).ToArray();
    private static readonly RegisterInfo[] PiaRegisters = [new("PRA", 0, RegisterAccess.ReadWrite), new("CRA", 1, RegisterAccess.ReadWrite, 0x3F, true), new("PRB", 2, RegisterAccess.ReadWrite), new("CRB", 3, RegisterAccess.ReadWrite, 0x3F, true)];
    private static readonly RegisterInfo[] ViaRegisters = [new("ORB",0,RegisterAccess.ReadWrite),new("ORA",1,RegisterAccess.ReadWrite),new("DDRB",2,RegisterAccess.ReadWrite,0xFF,true),new("DDRA",3,RegisterAccess.ReadWrite,0xFF,true),new("T1C-L",4,RegisterAccess.ReadWrite),new("T1C-H",5,RegisterAccess.ReadWrite),new("T1L-L",6,RegisterAccess.ReadWrite,0xFF,true),new("T1L-H",7,RegisterAccess.ReadWrite,0xFF,true),new("T2C-L",8,RegisterAccess.ReadWrite),new("T2C-H",9,RegisterAccess.ReadWrite),new("SR",10,RegisterAccess.ReadWrite),new("ACR",11,RegisterAccess.ReadWrite,0xFF,true),new("PCR",12,RegisterAccess.ReadWrite,0xFF,true),new("IFR",13,RegisterAccess.ReadWrite),new("IER",14,RegisterAccess.ReadWrite),new("ORA-NH",15,RegisterAccess.ReadWrite)];
    private static readonly RegisterInfo[] PitRegisters = Enumerable.Range(0, 4).Select(static offset => new RegisterInfo(offset == 3 ? "CTRL" : $"CNT{offset}", offset, offset == 3 ? RegisterAccess.WriteOnly : RegisterAccess.ReadWrite)).ToArray();
    // Po resecie 8255 ma porty A/B/C jako wejścia (tryb 0x9B): odczyt zwraca stan wyprowadzeń, a nie zapisany wzorzec, więc bez PatternSafe.
    private static readonly RegisterInfo[] PpiRegisters = [new("A",0,RegisterAccess.ReadWrite),new("B",1,RegisterAccess.ReadWrite),new("C",2,RegisterAccess.ReadWrite),new("CTRL",3,RegisterAccess.WriteOnly)];

    public static IReadOnlyList<ChipCatalogEntry> All { get; } =
    [
        Memory("pia6820", "PIA 6820", "Wspólne 65xx", 1_000_000, static () => new Pia6820(), PiaRegisters, static d => ((Pia6820)d).IrqA || ((Pia6820)d).IrqB),
        Memory("via6522", "VIA 6522", "Wspólne 65xx", 1_000_000, static () => new Via6522(), ViaRegisters, static d => ((Via6522)d).Irq),
        Memory("cia6526", "CIA 6526", "Commodore", Cia6526.PalClockHz, static () => new Cia6526(), CiaRegisters, static d => ((Cia6526)d).IrqAsserted),
        Memory("vic2", "VIC-II", "Commodore", Cia6526.PalClockHz, static () => new CycleVicIIHost(static _ => 0, static _ => 0), VicRegisters, static d => ((CycleVicIIHost)d).Irq),
        Memory("sid", "SID", "Commodore", Cia6526.PalClockHz, static () => new Mos6581Sid(), SidRegisters),
        Ports("pit8253", "PIT 8253", "IBM PC", 1_193_182, static () => new Pit8253(), 0, PitRegisters),
        Ports("ppi8255", "PPI 8255", "IBM PC", 4_772_727, static () => new Ppi8255(), 0, PpiRegisters),
        Ports("pic8259", "PIC 8259", "IBM PC", 4_772_727, static () => new Pic8259(), 0x20, PicRegisters, static d => ((Pic8259)d).InterruptPending),
        Ports("dma8237", "DMA 8237", "IBM PC", 4_772_727, static () => new Dma8237(), 0, DmaRegisters),
        Ports("uart8250", "UART 8250", "IBM PC", 4_772_727, static () => new Uart8250(static () => { }, 4_772_727), 0x3F8, UartRegisters),
        Ports("kbc8042", "KBC 8042", "IBM PC", 4_772_727, static () => new Kbc8042(), 0x60, KbcRegisters),
        Ports("cmos146818", "CMOS MC146818", "IBM PC", 32_768, static () => new Cmos146818(cpuClockHz: 32_768), 0x70, CmosRegisters),
        Ports("fdc765", "NEC µPD765", "Wieloplatformowe", 4_772_727, static () => new Fdc765(NullFdcDma.Instance, static () => { }, 4_772_727), 0x3F0, FdcRegisters),
        Ports("crtc6545", "CRTC 6545", "IBM PC", 1_789_773, static () => new Crtc6545(), 0, CrtcRegisters),
        Device("covox", "Covox", "IBM PC", 4_410_000, static () => new Covox(4_410_000), d => ChipBus.Custom(d, static _ => 0xFF, (_, value) => ((Covox)d).Write(value)), CovoxRegisters),
        Memory("ay8910", "AY-3-8910", "MSX / Amstrad CPC", Ay38910.DefaultClockHz, static () => new Ay38910(), AyRegisters),
        Ports("opl2", "AdLib OPL2 (YM3812)", "IBM PC", 4_772_727, static () => new AdLibOpl2(4_772_727), 0x388, OplRegisters),
        Memory("antic", "ANTIC", "Atari 800", AtariPokey.NtscClockHz, static () => new AtariAntic(static _ => 0, new AtariGtia()), AnticRegisters),
        Memory("gtia", "GTIA", "Atari 800", AtariPokey.NtscClockHz, static () => new AtariGtia(), GtiaRegisters),
        Memory("pokey", "POKEY", "Atari 800", AtariPokey.NtscClockHz, static () => new AtariPokey(), PokeyRegisters),
        Ports("soundblaster","Sound Blaster 2.0", "IBM PC", 4_772_727, static () => new SoundBlaster(4_772_727, NullSoundBlasterDma.Instance, static () => { }), 0x220, SbRegisters),
    ];

    private static ChipCatalogEntry Memory(string id, string name, string group, long clock, Func<IMemoryMapped> create, IReadOnlyList<RegisterInfo> registers, Func<IDevice, bool>? irq = null) => new(id, name, group, clock, create, d => ChipBus.Memory((IMemoryMapped)d), registers, irq);
    private static ChipCatalogEntry Ports(string id, string name, string group, long clock, Func<IPortMapped> create, ushort basePort, IReadOnlyList<RegisterInfo> registers, Func<IDevice, bool>? irq = null) => new(id, name, group, clock, create, d => ChipBus.Ports((IPortMapped)d, basePort), registers, irq);
    /// <summary>Układ bez mapy portów (np. Covox: jeden zapis na porcie). Magistrala testera jest budowana przez ChipBus.Custom.</summary>
    private static ChipCatalogEntry Device(string id, string name, string group, long clock, Func<IDevice> create, Func<IDevice, ChipBus> bus, IReadOnlyList<RegisterInfo> registers) => new(id, name, group, clock, create, bus, registers);
}

/// <summary>Atrapa DMA dla testera FDC: kanał nieaktywny (zapis i odczyt zwracają false).</summary>
internal sealed class NullFdcDma : IFdcDma
{
    public static readonly NullFdcDma Instance = new();
    public bool Write(byte value, out bool terminalCount) { terminalCount = false; return false; }
    public bool Read(out byte value, out bool terminalCount) { value = 0; terminalCount = false; return false; }
}

/// <summary>Atrapa DMA dla testera Sound Blastera: brak danych z pamięci.</summary>
internal sealed class NullSoundBlasterDma : ISoundBlasterDma
{
    public static readonly NullSoundBlasterDma Instance = new();
    public bool ReadByte(out byte value, out bool terminalCount) { value = 0; terminalCount = false; return false; }
}
