using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.ChipDemos.Tools;

public sealed record ChipCatalogEntry(string Id, string Name, string Group, long ClockHz, Func<IDevice> Create, Func<IDevice, ChipBus> Bus, IReadOnlyList<RegisterInfo> Registers, Func<IDevice, bool>? Irq = null);

/// <summary>Etap 1 (T13.04): układy z demonstracjami timerów i portów. Reszta rodzin dochodzi w etapie 3.</summary>
public static class ChipCatalog
{
    private static readonly RegisterInfo[] PiaRegisters = [new("PRA", 0, RegisterAccess.ReadWrite), new("CRA", 1, RegisterAccess.ReadWrite, 0x3F, true), new("PRB", 2, RegisterAccess.ReadWrite), new("CRB", 3, RegisterAccess.ReadWrite, 0x3F, true)];
    private static readonly RegisterInfo[] ViaRegisters = [new("ORB",0,RegisterAccess.ReadWrite),new("ORA",1,RegisterAccess.ReadWrite),new("DDRB",2,RegisterAccess.ReadWrite,0xFF,true),new("DDRA",3,RegisterAccess.ReadWrite,0xFF,true),new("T1C-L",4,RegisterAccess.ReadWrite),new("T1C-H",5,RegisterAccess.ReadWrite),new("T1L-L",6,RegisterAccess.ReadWrite,0xFF,true),new("T1L-H",7,RegisterAccess.ReadWrite,0xFF,true),new("T2C-L",8,RegisterAccess.ReadWrite),new("T2C-H",9,RegisterAccess.ReadWrite),new("SR",10,RegisterAccess.ReadWrite),new("ACR",11,RegisterAccess.ReadWrite,0xFF,true),new("PCR",12,RegisterAccess.ReadWrite,0xFF,true),new("IFR",13,RegisterAccess.ReadWrite),new("IER",14,RegisterAccess.ReadWrite),new("ORA-NH",15,RegisterAccess.ReadWrite)];
    private static readonly RegisterInfo[] PitRegisters = Enumerable.Range(0, 4).Select(static offset => new RegisterInfo(offset == 3 ? "CTRL" : $"CNT{offset}", offset, offset == 3 ? RegisterAccess.WriteOnly : RegisterAccess.ReadWrite)).ToArray();
    private static readonly RegisterInfo[] PpiRegisters = [new("A",0,RegisterAccess.ReadWrite,0xFF,true),new("B",1,RegisterAccess.ReadWrite,0xFF,true),new("C",2,RegisterAccess.ReadWrite,0xFF,true),new("CTRL",3,RegisterAccess.WriteOnly)];

    public static IReadOnlyList<ChipCatalogEntry> All { get; } =
    [
        Memory("pia6820", "PIA 6820", "Wspólne 65xx", 1_000_000, static () => new Pia6820(), PiaRegisters, static d => ((Pia6820)d).IrqA || ((Pia6820)d).IrqB),
        Memory("via6522", "VIA 6522", "Wspólne 65xx", 1_000_000, static () => new Via6522(), ViaRegisters, static d => ((Via6522)d).Irq),
        Ports("pit8253", "PIT 8253", "IBM PC", 1_193_182, static () => new Pit8253(), 0, PitRegisters),
        Ports("ppi8255", "PPI 8255", "IBM PC", 4_772_727, static () => new Ppi8255(), 0, PpiRegisters),
    ];

    private static ChipCatalogEntry Memory(string id, string name, string group, long clock, Func<IMemoryMapped> create, IReadOnlyList<RegisterInfo> registers, Func<IDevice, bool>? irq = null) => new(id, name, group, clock, create, d => ChipBus.Memory((IMemoryMapped)d), registers, irq);
    private static ChipCatalogEntry Ports(string id, string name, string group, long clock, Func<IPortMapped> create, ushort basePort, IReadOnlyList<RegisterInfo> registers) => new(id, name, group, clock, create, d => ChipBus.Ports((IPortMapped)d, basePort), registers);
}
