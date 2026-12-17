using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Microsoft Z-80 SoftCard for slot 5 with Apple II memory address translation.</summary>
public sealed class Apple2Z80Card : IApple2SlotSpaceCard
{
    public const int Slot = 5;
    private readonly CpuZ80 _cpu;
    private bool _z80Active;

    public Apple2Z80Card(Apple2Bus appleBus)
    {
        ArgumentNullException.ThrowIfNull(appleBus);
        _cpu = new CpuZ80(new Z80MemoryBus(appleBus), new NullPortBus());
    }

    public string Name => "Microsoft Z-80 SoftCard (slot 5)";
    public bool HasSlotRom => false;
    public bool HasExpansionRom => false;
    public bool HasSlotSpaceIo => true;
    public bool IsZ80Active => _z80Active;
    public CpuZ80 Cpu => _cpu;

    public byte ReadIo(uint offset) => 0xFF;

    public void WriteIo(uint offset, byte value) => _z80Active = !_z80Active;

    public byte ReadSlotSpace(uint offset) => 0xFF;

    public void WriteSlotSpace(uint offset, byte value) => _z80Active = !_z80Active;

    public byte ReadRom(uint offset) => 0xFF;
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public int Step() => _cpu.Step().Cycles;

    public void Reset()
    {
        _z80Active = false;
        _cpu.Reset();
    }

    public void Advance(long cycles) { }

    public static uint TranslateAddress(ushort z80Address) => z80Address switch
    {
        < 0xB000 => (uint)(z80Address + 0x1000),
        < 0xE000 => (uint)(z80Address + 0x2000),
        < 0xF000 => (uint)(z80Address - 0x2000),
        _ => (uint)(z80Address - 0xF000),
    };

    private sealed class Z80MemoryBus(Apple2Bus appleBus) : IBus
    {
        public byte Read(uint address) => appleBus.Read(TranslateAddress((ushort)address));
        public void Write(uint address, byte value) => appleBus.Write(TranslateAddress((ushort)address), value);
        public byte Peek(ushort address) => appleBus.Peek((ushort)TranslateAddress(address));
    }

    private sealed class NullPortBus : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
