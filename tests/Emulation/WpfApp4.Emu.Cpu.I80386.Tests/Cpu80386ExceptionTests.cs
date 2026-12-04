using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386ExceptionTests
{
    [Fact]
    public void FaultDuringContributoryFaultDelivery_ShouldDeliverDoubleFaultWithZeroErrorCode()
    {
        var (cpu, bus) = Create();
        Gate(bus, 13, 0x38, 0x300); // GP delivery itself faults on an invalid code selector.
        Gate(bus, 8, 8, 0x200);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        cpu.State.Shutdown.Should().BeFalse();
        Read32(bus, 0x7FF0).Should().Be(0); // #DF error code
    }

    [Fact]
    public void FaultDuringDoubleFaultDelivery_ShouldEnterShutdown()
    {
        var (cpu, bus) = Create();
        Gate(bus, 13, 0x38, 0x300);
        Gate(bus, 8, 0x38, 0x200);

        cpu.Step();

        cpu.State.Shutdown.Should().BeTrue();
        cpu.State.Halted.Should().BeTrue();
    }

    [Fact]
    public void GeneralProtectionFault_ShouldPushFaultingEipAndSelectorErrorCode()
    {
        var (cpu, bus) = Create();
        Gate(bus, 13, 8, 0x200);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        Read32(bus, 0x7FF4).Should().Be(0x100);
        Read32(bus, 0x7FF0).Should().Be(0x38);
    }

    [Fact]
    public void BenignFaultFollowedByContributoryDeliveryFault_ShouldDeliverSecondFault()
    {
        var (cpu, bus) = Create([0x0F, 0xFF]); // Reserved extended opcode raises #UD.
        Gate(bus, 6, 0x38, 0x300); // #UD gate raises #GP(0x38).
        Gate(bus, 13, 8, 0x200);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        cpu.State.Shutdown.Should().BeFalse();
        Read32(bus, 0x7FF4).Should().Be(0x100);
        Read32(bus, 0x7FF0).Should().Be(0x38);
    }

    [Fact]
    public void WordIo_ShouldCheckBothPortsWhenBitmapCrossesByteBoundary()
    {
        var ports = new Moq.Mock<WpfApp4.Emu.Abstractions.IPortBus>();
        var (cpu, bus) = Create([0xE5, 0xFF], ports.Object);
        Descriptor(bus, 0x1018, 0, 0xFFFFF, 0xFB, 0xC);
        Descriptor(bus, 0x1020, 0, 0xFFFFF, 0xF3, 0xC);
        cpu.State.CS = 0x1B; cpu.State.SS = 0x23;
        cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.SsCache = new(0x23, 0, uint.MaxValue, 0xF3, true, false, true);
        cpu.State.TrCache = new(0x30, 0x3000, 0x100, 0x8B, false, false, true);
        cpu.State.IoMapBase = 0x68;
        bus.Write(0x3000 + 0x68 + (0x100 >> 3), 1); // deny port 0x100, the second byte of IN AX, 0xFF
        Gate(bus, 13, 0x1B, 0x200);

        cpu.Step();

        ports.Verify(x => x.In(0xFF), Moq.Times.Never);
        cpu.State.EIP.Should().Be(0x200);
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(byte[]? code = null, WpfApp4.Emu.Abstractions.IPortBus? ports = null)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, ports ?? Moq.Mock.Of<WpfApp4.Emu.Abstractions.IPortBus>());
        cpu.State.CR0 = 1;
        cpu.State.CS = 8; cpu.State.SS = 0x10; cpu.State.ESP = 0x8000; cpu.State.EFLAGS = 2;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x37;
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        cpu.State.EIP = 0x100;
        if (code is null)
        {
            // Far JMP to selector 0x38 raises #GP(0x38).
            code = [0xEA, 0, 0, 0, 0, 0x38, 0];
        }
        for (var i = 0; i < code.Length; i++) bus.Write(0x100u + (uint)i, code[i]);
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC);
        Descriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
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

    private static void Gate(Ram bus, int vector, ushort selector, uint offset)
    {
        var address = 0x5000u + (uint)vector * 8;
        bus.Write(address, (byte)offset); bus.Write(address + 1, (byte)(offset >> 8));
        bus.Write(address + 2, (byte)selector); bus.Write(address + 3, (byte)(selector >> 8));
        bus.Write(address + 5, 0x8E); bus.Write(address + 6, (byte)(offset >> 16)); bus.Write(address + 7, (byte)(offset >> 24));
    }

    private static uint Read32(Ram bus, uint address) => bus.Read(address) | ((uint)bus.Read(address + 1) << 8)
        | ((uint)bus.Read(address + 2) << 16) | ((uint)bus.Read(address + 3) << 24);

    private sealed class Ram : WpfApp4.Emu.Abstractions.IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
