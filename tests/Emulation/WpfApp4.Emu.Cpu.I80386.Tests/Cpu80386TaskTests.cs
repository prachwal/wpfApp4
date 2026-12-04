using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386TaskTests
{
    [Fact]
    public void FarJmpToTss_ShouldSaveOldTaskAndLoad32BitState()
    {
        var (cpu, bus) = Create([0xEA, 0, 0, 0, 0, 0x28, 0]);
        var oldEax = cpu.State.EAX = 0x11223344;
        cpu.State.CR3 = 0x1000;
        PrepareTasks(cpu, bus);
        Write32(bus, 0x401C, 0x2000);
        Write32(bus, 0x4020, 0x200); Write32(bus, 0x4024, 0x202);
        Write32(bus, 0x4028, 0xAABBCCDD); Write32(bus, 0x4038, 0x9000);
        Write16(bus, 0x4048, 0x10); Write16(bus, 0x404C, 8); Write16(bus, 0x4050, 0x10);
        Write16(bus, 0x4054, 0x10); Write16(bus, 0x4066, 0x68);

        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x28);
        cpu.State.EIP.Should().Be(0x200);
        cpu.State.EAX.Should().Be(0xAABBCCDD);
        cpu.State.ESP.Should().Be(0x9000);
        cpu.State.CR3.Should().Be(0x2000);
        cpu.State.IoMapBase.Should().Be(0x68);
        (cpu.State.CR0 & 8).Should().Be(8);
        bus.Read(0x3000 + 32).Should().Be(0x07); // old task resumes after far JMP
        bus.Read(0x3000 + 40).Should().Be((byte)oldEax);
        bus.Read(0x1035).Should().Be(0x89); // old TSS becomes available
        bus.Read(0x102D).Should().Be(0x8B); // new TSS becomes busy
    }

    [Fact]
    public void TaskSwitchWithVmFlag_ShouldLoadRealModeSegmentCaches()
    {
        var (cpu, bus) = Create([0xEA, 0, 0, 0, 0, 0x28, 0]);
        PrepareTasks(cpu, bus);
        Write32(bus, 0x401C, 0x2000); Write32(bus, 0x4020, 0x200);
        Write32(bus, 0x4024, 0x23002); Write32(bus, 0x4038, 0x7000);
        Write16(bus, 0x4048, 0x11); Write16(bus, 0x404C, 0x456); Write16(bus, 0x4050, 0x789);
        Write16(bus, 0x4054, 0x22); Write16(bus, 0x4058, 0x33); Write16(bus, 0x405C, 0x44);
        Write16(bus, 0x4066, 0x68);

        cpu.Step();

        cpu.State.CS.Should().Be(0x456); cpu.State.SS.Should().Be(0x789);
        cpu.State.ES.Should().Be(0x11); cpu.State.DS.Should().Be(0x22);
        cpu.State.FS.Should().Be(0x33); cpu.State.GS.Should().Be(0x44);
        cpu.State.CsCache.Base.Should().Be(0x4560); cpu.State.SsCache.Base.Should().Be(0x7890);
        cpu.State.EIP.Should().Be(0x200); cpu.State.ESP.Should().Be(0x7000);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
    }

    [Fact]
    public void FarCallTaskAndIret_ShouldSetBacklinkAndRestoreNestedTask()
    {
        var (cpu, bus) = Create([0x9A, 0, 0, 0, 0, 0x28, 0]);
        PrepareTasks(cpu, bus);
        Write32(bus, 0x401C, 0x2000);
        cpu.State.EAX = 0x12345678; cpu.State.CR3 = 0x1000;
        Write32(bus, 0x4020, 0x200); Write32(bus, 0x4024, 0x202);
        Write32(bus, 0x4028, 0xDEADBEEF); Write32(bus, 0x4038, 0x9000);
        Write16(bus, 0x4048, 0x10); Write16(bus, 0x404C, 8); Write16(bus, 0x4050, 0x10); Write16(bus, 0x4054, 0x10);
        bus.Write(0x200, 0xCF);

        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x28);
        (cpu.State.EFLAGS & 0x4000).Should().Be(0x4000);
        bus.Read(0x4000).Should().Be(0x30);
        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x30);
        cpu.State.EAX.Should().Be(0x12345678);
        cpu.State.CR3.Should().Be(0x1000);
        cpu.State.EIP.Should().Be(0x107);
        (cpu.State.EFLAGS & 0x4000).Should().Be(0);
        bus.Read(0x102D).Should().Be(0x89); // returned-from task becomes available
        bus.Read(0x1035).Should().Be(0x8B); // backlink task remains busy
    }

    [Fact]
    public void TaskGateException_ShouldSwitchTaskAndPushErrorCodeOnNewStack()
    {
        var (cpu, bus) = Create([0x8B, 0x03]);
        PrepareTasks(cpu, bus);
        cpu.State.DS = 0; cpu.State.DsCache = default;
        Write32(bus, 0x4020, 0x200); Write32(bus, 0x4024, 2); Write32(bus, 0x4038, 0x9000);
        Write16(bus, 0x404C, 8); Write16(bus, 0x4050, 0x10); Write16(bus, 0x4054, 0x10);
        Gate(bus, 0x5000 + 13 * 8, 0x28, 0, 0x85); // present ring-0 task gate
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;

        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x28);
        cpu.State.EIP.Should().Be(0x200);
        cpu.State.ESP.Should().Be(0x8FFC);
        bus.Read(0x8FFC).Should().Be(0); // #GP(0) error code
        (cpu.State.EFLAGS & 0x4000).Should().Be(0x4000);
        bus.Read(0x4000).Should().Be(0x30); // task-gate backlink
    }

    [Fact]
    public void IoBitmap_ShouldBlockProtectedPortBeforeTouchingDevice()
    {
        var ports = new Moq.Mock<IPortBus>();
        var (cpu, bus) = Create([0xE4, 0x80], ports.Object);
        Descriptor(bus, 0x1018, 0, 0xFFFFF, 0xFB, 0xC);
        cpu.State.CS = 0x1B; cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.SS = 0x23; cpu.State.SsCache = new(0x23, 0, uint.MaxValue, 0xF3, true, false, true);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        Gate(bus, 0x5000 + 13 * 8, 0x1B, 0x200, 0xEE);
        Gate(bus, 0x5000 + 0x80 * 8, 0x1B, 0x210, 0xEE);
        cpu.State.TrCache = new(0x30, 0x3000, 0x100, 0x8B, false, false, true);
        cpu.State.IoMapBase = 0x68;
        bus.Write(0x3000 + 0x68 + (0x80 >> 3), 1);
        cpu.Step();

        ports.Verify(x => x.In(0x80), Moq.Times.Never);
        cpu.State.EIP.Should().Be(0x200);
    }

    [Fact]
    public void IoBitmap_ShouldBlockVirtual8086PortBeforeTouchingDevice()
    {
        var ports = new Moq.Mock<IPortBus>();
        var (cpu, bus) = Create([0xE4, 0x80], ports.Object);
        cpu.State.CS = 0x1234; cpu.State.CsCache = new(0x1234, 0x12340, 0xFFFF, 0x9B, false, false, true);
        bus.Write(0x12440, 0xE4); bus.Write(0x12441, 0x80);
        cpu.State.EFLAGS = 0x20002; cpu.State.SS = 0x5678; cpu.State.ESP = 0x7000;
        cpu.State.TrCache = new(0x30, 0x3000, 0x100, 0x8B, false, false, true);
        cpu.State.IoMapBase = 0x68; Write32(bus, 0x3004, 0x9000); Write16(bus, 0x3008, 0x10);
        bus.Write(0x3000 + 0x68 + (0x80 >> 3), 1);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC);
        Descriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
        Gate(bus, 0x5000 + 13 * 8, 8, 0x200, 0x8E);

        cpu.Step();

        ports.Verify(x => x.In(0x80), Moq.Times.Never);
        cpu.State.CS.Should().Be(8); cpu.State.EIP.Should().Be(0x200);
        (cpu.State.EFLAGS & 0x20000).Should().Be(0);
    }

    [Fact]
    public void IoBitmap_ShouldBlockVirtual8086PortEvenWhenIopl3()
    {
        var ports = new Moq.Mock<IPortBus>();
        var (cpu, bus) = Create([0xE4, 0x80], ports.Object);
        cpu.State.CS = 0x1234; cpu.State.CsCache = new(0x1234, 0x12340, 0xFFFF, 0x9B, false, false, true);
        bus.Write(0x12440, 0xE4); bus.Write(0x12441, 0x80);
        cpu.State.EFLAGS = 0x23002; cpu.State.SS = 0x5678; cpu.State.ESP = 0x7000;
        cpu.State.TrCache = new(0x30, 0x3000, 0x100, 0x8B, false, false, true);
        cpu.State.IoMapBase = 0x68; Write32(bus, 0x3004, 0x9000); Write16(bus, 0x3008, 0x10);
        bus.Write(0x3000 + 0x68 + (0x80 >> 3), 1);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC);
        Descriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
        Gate(bus, 0x5000 + 13 * 8, 8, 0x200, 0x8E);

        cpu.Step();

        ports.Verify(x => x.In(0x80), Moq.Times.Never);
        cpu.State.CS.Should().Be(8); cpu.State.EIP.Should().Be(0x200);
        (cpu.State.EFLAGS & 0x20000).Should().Be(0);
    }

    [Fact]
    public void IoBitmap_ShouldAllowVirtual8086PortWhenBitClearAndIopl3()
    {
        var ports = new Moq.Mock<IPortBus>();
        var (cpu, bus) = Create([0xE4, 0x80], ports.Object);
        cpu.State.CS = 0x1234; cpu.State.CsCache = new(0x1234, 0x12340, 0xFFFF, 0x9B, false, false, true);
        bus.Write(0x12440, 0xE4); bus.Write(0x12441, 0x80);
        cpu.State.EFLAGS = 0x23002; cpu.State.SS = 0x5678; cpu.State.ESP = 0x7000;
        cpu.State.TrCache = new(0x30, 0x3000, 0x100, 0x8B, false, false, true);
        cpu.State.IoMapBase = 0x68; Write32(bus, 0x3004, 0x9000); Write16(bus, 0x3008, 0x10);
        bus.Write(0x3000 + 0x68 + (0x80 >> 3), 0);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;

        cpu.Step();

        ports.Verify(x => x.In(0x80), Moq.Times.Once);
        cpu.State.CS.Should().Be(0x1234); cpu.State.EIP.Should().Be(0x102);
    }

    [Fact]
    public void ShortTss_ShouldRaiseTsWithoutChangingCurrentTask()
    {
        var (cpu, bus) = Create([0xEA, 0, 0, 0, 0, 0x28, 0]);
        PrepareTasks(cpu, bus);
        Descriptor(bus, 0x1028, 0x4000, 0x66, 0x89, 0);
        Gate(bus, 0x5000 + 10 * 8, 8, 0x200, 0x8E);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;

        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x30);
        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0x28);
        (cpu.State.CR0 & 8).Should().Be(0);
        bus.Read(0x1035).Should().Be(0x8B);
        bus.Read(0x102D).Should().Be(0x89);
    }

    [Fact]
    public void NotPresentTss_ShouldRaiseNpWithoutChangingCurrentTask()
    {
        var (cpu, bus) = Create([0xEA, 0, 0, 0, 0, 0x28, 0]);
        PrepareTasks(cpu, bus);
        Descriptor(bus, 0x1028, 0x4000, 0x67, 0x09, 0);
        Gate(bus, 0x5000 + 11 * 8, 8, 0x200, 0x8E);
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;

        cpu.Step();

        cpu.State.TrSelector.Should().Be(0x30);
        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0x28);
        bus.Read(0x1035).Should().Be(0x8B);
        bus.Read(0x102D).Should().Be(0x09);
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(byte[] code, IPortBus? ports = null)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, ports ?? Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 1; cpu.State.CS = 8; cpu.State.SS = 0x10; cpu.State.DS = 0x10;
        cpu.State.EIP = 0x100; cpu.State.ESP = 0x8000; cpu.State.EFLAGS = 2;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SsCache = cpu.State.DsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.EsCache = cpu.State.FsCache = cpu.State.GsCache = cpu.State.DsCache;
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x37;
        for (var i = 0; i < code.Length; i++) bus.Write(0x100u + (uint)i, code[i]);
        return (cpu, bus);
    }

    private static void PrepareTasks(Cpu80386 cpu, Ram bus)
    {
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC);
        Descriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
        Descriptor(bus, 0x1028, 0x4000, 0x67, 0x89, 0); // new available TSS
        Descriptor(bus, 0x1030, 0x3000, 0x67, 0x8B, 0); // current busy TSS
        cpu.State.TrSelector = 0x30; cpu.State.TrCache = new(0x30, 0x3000, 0x67, 0x8B, false, false, true);
    }

    private static void Descriptor(Ram bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Write(address, (byte)limit); bus.Write(address + 1, (byte)(limit >> 8));
        bus.Write(address + 2, (byte)baseAddress); bus.Write(address + 3, (byte)(baseAddress >> 8));
        bus.Write(address + 4, (byte)(baseAddress >> 16)); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4)));
        bus.Write(address + 7, (byte)(baseAddress >> 24));
    }

    private static void Write16(Ram bus, uint address, ushort value)
    {
        bus.Write(address, (byte)value); bus.Write(address + 1, (byte)(value >> 8));
    }

    private static void Write32(Ram bus, uint address, uint value)
    {
        for (var i = 0; i < 4; i++) bus.Write(address + (uint)i, (byte)(value >> (i * 8)));
    }

    private static void Gate(Ram bus, uint address, ushort selector, uint offset, byte access)
    {
        bus.Write(address, (byte)offset); bus.Write(address + 1, (byte)(offset >> 8));
        bus.Write(address + 2, (byte)selector); bus.Write(address + 3, (byte)(selector >> 8));
        bus.Write(address + 4, 0); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(offset >> 16)); bus.Write(address + 7, (byte)(offset >> 24));
    }

    private sealed class Ram : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
