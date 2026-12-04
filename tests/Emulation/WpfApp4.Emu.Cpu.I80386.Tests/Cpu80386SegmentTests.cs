using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386SegmentTests
{
    [Fact]
    public void MovDs_ShouldLoadDataDescriptorAndNullSelectorInvalidatesCache()
    {
        var (cpu, bus) = Create([0x8E, 0xD8, 0x8B, 0x03, 0x8E, 0xD8, 0x8B, 0x03]);
        Descriptor(bus, 0x1010, 0x2000, 0xFFFFF, 0x92, 0xC);
        cpu.State.AX = 0x10;
        bus.Write(0x2000, 0x78); bus.Write(0x2001, 0x56); bus.Write(0x2002, 0x34); bus.Write(0x2003, 0x12);

        cpu.Step(); cpu.State.EBX = 0; cpu.Step();
        cpu.State.EAX.Should().Be(0x12345678);
        cpu.State.AX = 0;
        cpu.Step();
        cpu.State.DsCache.Valid.Should().BeFalse();
        ConfigureFaultGate(cpu, bus, 13);
        cpu.Step();
        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0);
    }

    [Fact]
    public void Les_ShouldLoadProtectedModeDescriptorCache()
    {
        var (cpu, bus) = Create([0xC4, 0x03]);
        Descriptor(bus, 0x1010, 0x4000, 0xFFFF, 0x92, 0x4);
        cpu.State.EBX = 0x3000;
        bus.Write(0x3000, 0x78); bus.Write(0x3001, 0x56); bus.Write(0x3002, 0x34); bus.Write(0x3003, 0x12);
        bus.Write(0x3004, 0x10); bus.Write(0x3005, 0x00);

        cpu.Step();

        cpu.State.EAX.Should().Be(0x12345678);
        cpu.State.ES.Should().Be(0x10);
        cpu.State.EsCache.Base.Should().Be(0x4000);
        cpu.State.EsCache.Default32Bit.Should().BeTrue();
    }

    [Fact]
    public void WriteToCodeSegment_ShouldRaiseGeneralProtectionWithZeroErrorCode()
    {
        var (cpu, bus) = Create([0x89, 0x07]);
        cpu.State.DS = cpu.State.CS;
        cpu.State.DsCache = cpu.State.CsCache;
        cpu.State.EBX = 0x3000;
        cpu.State.EAX = 0x1234;
        ConfigureFaultGate(cpu, bus, 13);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0); // #GP(0), not the DS selector.
    }

    [Fact]
    public void MovDs_ShouldEnforceDplAndRplWithoutChangingSelectorOnFault()
    {
        var (cpu, bus) = Create([0x8E, 0xD8]);
        cpu.State.CS = 0x0B; cpu.State.CsCache = cpu.State.CsCache with { Selector = 0x0B };
        Descriptor(bus, 0x1010, 0x2000, 0xFFFF, 0x92, 0);
        cpu.State.AX = 0x10;
        ConfigureFaultGate(cpu, bus, 13);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0x10);
        cpu.State.DS.Should().Be(0);
    }

    [Fact]
    public void ExpandDownDataSegment_ShouldAcceptOffsetsAboveLimitAndRejectOffsetsBelowIt()
    {
        var (cpu, bus) = Create([0x8E, 0xD8, 0x8B, 0x03]);
        Descriptor(bus, 0x1010, 0x2000, 0x0FFF, 0x96, 0x4);
        cpu.State.AX = 0x10; cpu.State.EBX = 0x1000;
        bus.Write(0x3000, 0xEF); bus.Write(0x3001, 0xBE); bus.Write(0x3002, 0xAD); bus.Write(0x3003, 0xDE);

        cpu.Step(); cpu.Step();
        cpu.State.EAX.Should().Be(0xDEADBEEF);
        cpu.State.EIP = 0x102; cpu.State.EBX = 0x0FFF;
        ConfigureFaultGate(cpu, bus, 13);
        cpu.Step();
        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0); // #GP(0): limit segmentu daje kod błędu 0
    }

    [Fact]
    public void Push_ShouldUseSsDefault32BitStackPointer()
    {
        var (cpu, bus) = Create([0x50]);
        cpu.State.ESP = 0x10000;
        cpu.State.EAX = 0x12345678;

        cpu.Step();

        cpu.State.ESP.Should().Be(0xFFFC);
        bus.Read(0xFFFC).Should().Be(0x78);
        bus.Read(0xFFFF).Should().Be(0x12);
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(byte[] code)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 1; cpu.State.CS = 8; cpu.State.EIP = 0x100;
        cpu.State.ESP = 0x8000;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SS = 0x18; cpu.State.SsCache = new(0x18, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.DS = cpu.State.ES = cpu.State.FS = cpu.State.GS = 0;
        cpu.State.DsCache = cpu.State.EsCache = cpu.State.FsCache = cpu.State.GsCache = new(0, 0, 0xFFFF, 0x93, false, false, true);
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x1F;
        for (var i = 0; i < code.Length; i++) bus.Write(0x100u + (uint)i, code[i]);
        return (cpu, bus);
    }

    private static void Descriptor(Ram bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Write(address, (byte)limit); bus.Write(address + 1, (byte)(limit >> 8));
        bus.Write(address + 2, (byte)baseAddress); bus.Write(address + 3, (byte)(baseAddress >> 8));
        bus.Write(address + 4, (byte)(baseAddress >> 16)); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4)));
        bus.Write(address + 7, (byte)(baseAddress >> 24));
    }

    private static void ConfigureFaultGate(Cpu80386 cpu, Ram bus, byte vector)
    {
        var cpl = (byte)(cpu.State.CS & 3);
        var selector = (ushort)(0x18 | cpl);
        cpu.State.GdtrLimit = Math.Max(cpu.State.GdtrLimit, (ushort)0x1F);
        Descriptor(bus, cpu.State.GdtrBase + 0x18, 0, 0xFFFFF, (byte)(0x9B | (cpl << 5)), 0xC);
        var idt = cpu.State.IdtrBase = 0x5000;
        cpu.State.IdtrLimit = 0x7FF;
        var address = idt + (uint)vector * 8;
        bus.Write(address, 0); bus.Write(address + 1, 2);
        bus.Write(address + 2, (byte)selector); bus.Write(address + 3, (byte)(selector >> 8));
        bus.Write(address + 4, 0); bus.Write(address + 5, (byte)(0x8E | (cpl << 5)));
        bus.Write(address + 6, 0); bus.Write(address + 7, 0);
    }

    private sealed class Ram : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
