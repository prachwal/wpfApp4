using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386PagingTests
{
    [Fact]
    public void DebugTranslationDoesNotChangePageFlagsOrFaultState()
    {
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2004, 0x5007);

        Assert.True(cpu.TryTranslateDebugLinearAddress(0x1234, out uint physical));
        Assert.Equal(0x5234u, physical);
        Assert.False(cpu.TryTranslateDebugLinearAddress(0x2000, out _));
        Assert.Equal(0x2007u, Read32(bus, 0x1000));
        Assert.Equal(0x5007u, Read32(bus, 0x2004));
        Assert.Equal(0u, cpu.State.CR2);
    }

    [Fact]
    public void PageWalk_ShouldCombinePdePteAndOffsetAndSetAccessedDirty()
    {
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2004, 0x5007);

        cpu.TranslateLinearAddress(0x1234, write: true).Should().Be(0x5234);

        (Read32(bus, 0x1000) & 0x20).Should().Be(0x20);
        (Read32(bus, 0x2004) & 0x60).Should().Be(0x60);
    }

    [Fact]
    public void MissingPde_ShouldRaiseNonPresentPageFaultAndSetCr2()
    {
        var (cpu, bus) = Create();
        var fault = FluentActions.Invoking(() => cpu.TranslateLinearAddress(0xFEDCBA98, write: true))
            .Should().Throw<Cpu80386FaultException>().Which;

        fault.Vector.Should().Be(14);
        fault.ErrorCode.Should().Be(2);
        cpu.State.CR2.Should().Be(0xFEDCBA98);
        Read32(bus, 0x1000).Should().Be(0);
    }

    [Fact]
    public void MissingPte_ShouldSetPdeAccessedAndReportNonPresentRead()
    {
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);

        var fault = FluentActions.Invoking(() => cpu.TranslateLinearAddress(0x8000))
            .Should().Throw<Cpu80386FaultException>().Which;

        fault.Vector.Should().Be(14);
        fault.ErrorCode.Should().Be(0);
        cpu.State.CR2.Should().Be(0x8000);
        (Read32(bus, 0x1000) & 0x20).Should().Be(0x20);
    }

    [Fact]
    public void UserReadFromSupervisorPage_ShouldRaiseProtectionFaultWithUserBit()
    {
        var (cpu, bus) = Create(user: true);
        Map(bus, directoryFlags: 3, tableFlags: 3);

        var fault = FluentActions.Invoking(() => cpu.TranslateLinearAddress(0x1234))
            .Should().Throw<Cpu80386FaultException>().Which;

        fault.ErrorCode.Should().Be(5); // present + user read
        cpu.State.CR2.Should().Be(0x1234);
    }

    [Fact]
    public void SystemLinearBus_ShouldAccessSupervisorPageWhileInV86Mode()
    {
        var (cpu, bus) = Create(user: true);
        cpu.State.EFLAGS |= 0x20000;
        Map(bus, directoryFlags: 3, tableFlags: 3);
        bus.Write(0x5234, 0xA5);

        FluentActions.Invoking(() => cpu.LinearBus.Read(0x1234))
            .Should().Throw<Cpu80386FaultException>().Which.ErrorCode.Should().Be(5);
        cpu.SystemLinearBus.Read(0x1234).Should().Be(0xA5);
    }

    [Fact]
    public void UserWriteToReadOnlyPage_ShouldRaiseProtectionFaultWithWriteBit()
    {
        var (cpu, bus) = Create(user: true);
        Map(bus, directoryFlags: 5, tableFlags: 5);

        var fault = FluentActions.Invoking(() => cpu.TranslateLinearAddress(0x1234, write: true))
            .Should().Throw<Cpu80386FaultException>().Which;

        fault.ErrorCode.Should().Be(7); // present + write + user
    }

    [Fact]
    public void SupervisorWriteToReadOnlyPage_ShouldBeAllowedOn80386()
    {
        var (cpu, bus) = Create();
        Map(bus, directoryFlags: 5, tableFlags: 5);

        cpu.TranslateLinearAddress(0x1234, write: true).Should().Be(0x5234);
        (Read32(bus, 0x2004) & 0x40).Should().Be(0x40);
    }

    [Fact]
    public void LinearBus_ShouldTranslateReadsAndWritesAcrossPageBoundaries()
    {
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2004, 0x5007);
        Write32(bus, 0x2008, 0x6007);
        bus.Write(0x5FFF, 0x34);
        bus.Write(0x6000, 0x12);

        cpu.LinearBus.Read(0x1FFF).Should().Be(0x34);
        cpu.LinearBus.Read(0x2000).Should().Be(0x12);
        cpu.LinearBus.Write(0x1FFF, 0x78);
        cpu.LinearBus.Write(0x2000, 0x56);

        bus.Read(0x5FFF).Should().Be(0x78);
        bus.Read(0x6000).Should().Be(0x56);
    }

    [Fact]
    public void Tlb_ShouldRetainMappingUntilCr3Reload()
    {
        var (cpu, bus) = Create();
        Map(bus, directoryFlags: 7, tableFlags: 7);
        bus.Write(0x5234, 0x11);
        bus.Write(0x6234, 0x22);
        cpu.LinearBus.Read(0x1234).Should().Be(0x11);

        Write32(bus, 0x2004, 0x6007);
        cpu.LinearBus.Read(0x1234).Should().Be(0x11);

        Write32(bus, 0x2000, 0x7007);
        bus.Write(0x7100, 0x0F);
        bus.Write(0x7101, 0x22);
        bus.Write(0x7102, 0xD8); // MOV CR3,EAX
        cpu.State.EIP = 0x100;
        cpu.State.CsCache = new(8, 0, 0xFFFF, 0x9B, false, false, true);
        cpu.SetRegister("EAX", 0x1000);
        cpu.Step();

        cpu.LinearBus.Read(0x1234).Should().Be(0x22);
    }

    [Fact]
    public void Paging_ShouldApplyA20AfterLinearToPhysicalTranslation()
    {
        var bus = new global::WpfApp4.Emu.Machines.Pc.AtBus(global::WpfApp4.Emu.Machines.Pc.AtBus.MaxRamBytes, systemControlPortA: true); // port 92h exists only on PS/2 boards (IBM PS/2 Model 50 TR fig. 3-25)
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 0x80000000;
        cpu.State.CR3 = 0x1000;
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2010, 0x02100007);
        bus.Write(0x02000000, 0x31);

        cpu.LinearBus.Read(0x4000).Should().Be(0x31);
        bus.Out(0x92, 0x02);
        bus.Write(0x02100000, 0x42);
        cpu.LinearBus.Read(0x4000).Should().Be(0x42); // TLB keeps the physical page; A20 is applied dynamically by the bus.
        bus.Out(0x92, 0x00);
        cpu.LinearBus.Read(0x4000).Should().Be(0x31);
    }

    [Fact]
    public void PageFaultDuringOperandRead_ShouldEnterHandlerAndRetryInstructionAfterIret()
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 0x80000001;
        cpu.State.CR3 = 0x8000;
        cpu.State.CS = 8; cpu.State.SS = 0x10; cpu.State.ESP = 0x8000; cpu.State.EIP = 0x100;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.DsCache = new(0, 0, 0xFFFFF, 0x93, true, false, true);
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x37;
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        Write32(bus, 0x8000, 0x9007);
        for (uint page = 0; page < 8; page++) Write32(bus, 0x9000 + page * 4, page * 0x1000 | 7);
        WriteDescriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC);
        WriteDescriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
        WriteGate(bus, 0x5000 + 14 * 8, 8, 0x200);
        foreach (var (offset, value) in new (uint, byte)[] { (0x100, 0xA0), (0x101, 0x00), (0x102, 0x90), (0x103, 0x00), (0x104, 0x00), (0x200, 0x83), (0x201, 0xC4), (0x202, 0x04), (0x203, 0xCF) })
            bus.Write(offset, value);

        cpu.Step();

        cpu.State.CR2.Should().Be(0x9000);
        cpu.State.EIP.Should().Be(0x200);
        Read32(bus, 0x7FF0).Should().Be(0); // page-fault error code
        Write32(bus, 0x9000 + 9 * 4, 0xA007);
        bus.Write(0xA000, 0x77);
        cpu.Step(); // ADD ESP,4 drops the page-fault error code
        cpu.Step(); // IRET retries the faulting MOV
        cpu.State.EIP.Should().Be(0x100);
        cpu.Step();
        cpu.State.AL.Should().Be(0x77);
    }

    [Fact]
    public void TranslateLinearAddress_ShouldNotWritePdeOrPte_WhenAccessedAndDirtyAlreadySet()
    {
        // Arrange
        var backing = new Ram();
        var spy = new WriteSpyBus(backing);
        var cpu = new Cpu80386(spy, Mock.Of<IPortBus>());
        cpu.State.CR0 = 0x80000001;
        cpu.State.CR3 = 0x1000;
        cpu.State.CS = 8;
        Write32(backing, 0x1000, 0x2007 | 0x20);        // PDE 0: Accessed already set
        Write32(backing, 0x2004, 0x5007 | 0x20 | 0x40); // PTE for 0x1234: Accessed + Dirty already set
        Write32(backing, 0x1004, 0x3007);               // PDE 1: Accessed clear
        Write32(backing, 0x3004, 0x6007);               // PTE for 0x00401234: Accessed + Dirty clear
        Write32(backing, 0x1008, 0x4007 | 0x20);        // PDE 2: Accessed already set
        Write32(backing, 0x4004, 0x7007);               // PTE for 0x00801234: Accessed + Dirty clear

        // Act
        var preSetPhysical = cpu.TranslateLinearAddress(0x1234, write: true);
        var preSetWrites = spy.WriteCount;

        spy.ResetWrites();
        var readMissingPhysical = cpu.TranslateLinearAddress(0x00401234, write: false);
        var readMissingAddresses = spy.WrittenAddresses.ToArray();
        var pdeAfterRead = Read32(backing, 0x1004);
        var pteAfterRead = Read32(backing, 0x3004);

        spy.ResetWrites();
        var tlbHitWritePhysical = cpu.TranslateLinearAddress(0x00401234, write: true);
        var tlbHitWriteAddresses = spy.WrittenAddresses.ToArray();

        spy.ResetWrites();
        var pteOnlyPhysical = cpu.TranslateLinearAddress(0x00801234, write: true);
        var pteOnlyAddresses = spy.WrittenAddresses.ToArray();

        // Assert
        preSetPhysical.Should().Be(0x5234);
        preSetWrites.Should().Be(0);

        readMissingPhysical.Should().Be(0x6234);
        readMissingAddresses.Distinct().Should().BeEquivalentTo([0x1004u, 0x1005u, 0x1006u, 0x1007u, 0x3004u, 0x3005u, 0x3006u, 0x3007u]);
        (pdeAfterRead & 0x60).Should().Be(0x20);
        (pteAfterRead & 0x60).Should().Be(0x20);

        tlbHitWritePhysical.Should().Be(0x6234);
        tlbHitWriteAddresses.Distinct().Should().BeEquivalentTo([0x3004u, 0x3005u, 0x3006u, 0x3007u]);
        (Read32(backing, 0x3004) & 0x60).Should().Be(0x60);

        pteOnlyPhysical.Should().Be(0x7234);
        pteOnlyAddresses.Distinct().Should().BeEquivalentTo([0x4004u, 0x4005u, 0x4006u, 0x4007u]);
        Read32(backing, 0x1008).Should().Be(0x4027);
        (Read32(backing, 0x4004) & 0x60).Should().Be(0x60);
    }

    [Fact]
    public void LinearBusWideAccess_ShouldTranslatePageStraddlingReadsAndWritesAtomically()
    {
        // Arrange
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2004, 0x5007); // linear 0x1000..0x1FFF -> physical 0x5000..0x5FFF
        Write32(bus, 0x2008, 0x6007); // linear 0x2000..0x2FFF -> physical 0x6000..0x6FFF
        // linear 0x3000..0x3FFF intentionally left non-present

        // Act
        cpu.LinearBus.WriteWord(0x1100, 0xBEEF);
        cpu.LinearBus.WriteDword(0x1200, 0x12345678);
        var withinWord = cpu.LinearBus.ReadWord(0x1100);
        var withinDword = cpu.LinearBus.ReadDword(0x1200);

        cpu.LinearBus.WriteWord(0x1FFF, 0xABCD);
        var straddleWord = cpu.LinearBus.ReadWord(0x1FFF);
        cpu.LinearBus.WriteDword(0x1FFE, 0x55667788);
        var straddleDword1FFE = cpu.LinearBus.ReadDword(0x1FFE);
        cpu.LinearBus.WriteDword(0x1FFD, 0x11223344);
        var straddleDword1FFD = cpu.LinearBus.ReadDword(0x1FFD);

        bus.Write(0x6FFD, 0xAA);
        bus.Write(0x6FFE, 0xBB);
        bus.Write(0x6FFF, 0xCC);
        var wordFault = FluentActions.Invoking(() => cpu.LinearBus.WriteWord(0x2FFF, 0x9988))
            .Should().Throw<Cpu80386FaultException>().Which;
        var wordFaultCr2 = cpu.State.CR2;
        var byteAfterWordFault = bus.Read(0x6FFF);

        var dwordFault1FFD = FluentActions.Invoking(() => cpu.LinearBus.WriteDword(0x2FFD, 0x99887766))
            .Should().Throw<Cpu80386FaultException>().Which;
        var dwordFault1FFDCr2 = cpu.State.CR2;
        var dwordFault1FFE = FluentActions.Invoking(() => cpu.LinearBus.WriteDword(0x2FFE, 0x99887766))
            .Should().Throw<Cpu80386FaultException>().Which;

        // Assert
        withinWord.Should().Be(0xBEEF);
        withinDword.Should().Be(0x12345678);
        straddleWord.Should().Be(0xABCD);
        straddleDword1FFE.Should().Be(0x55667788);
        bus.Read(0x6001).Should().Be(0x55);
        straddleDword1FFD.Should().Be(0x11223344);
        bus.Read(0x5FFD).Should().Be(0x44);
        bus.Read(0x5FFE).Should().Be(0x33);
        bus.Read(0x5FFF).Should().Be(0x22);
        bus.Read(0x6000).Should().Be(0x11);

        wordFault.Vector.Should().Be(14);
        wordFaultCr2.Should().Be(0x3000);
        byteAfterWordFault.Should().Be(0xCC);

        dwordFault1FFD.Vector.Should().Be(14);
        dwordFault1FFDCr2.Should().Be(0x3000);
        dwordFault1FFE.Vector.Should().Be(14);
        bus.Read(0x6FFD).Should().Be(0xAA);
        bus.Read(0x6FFE).Should().Be(0xBB);
        bus.Read(0x6FFF).Should().Be(0xCC);
    }

    [Fact]
    public void FlushTlb_ShouldInvalidateMappingsAcrossCr3Reloads()
    {
        // Arrange
        var (cpu, bus) = Create();
        Write32(bus, 0x1000, 0x2007);
        Write32(bus, 0x2000, 0x7007); // code page 0x0000 -> 0x7000
        Write32(bus, 0x2004, 0x5007); // data page 0x1000 -> 0x5000
        Write32(bus, 0x9000, 0xA007); // second page directory at 0x9000
        Write32(bus, 0xA000, 0x7007);
        Write32(bus, 0xA004, 0xB007); // data page 0x1000 -> 0xB000
        bus.Write(0x5234, 0x11);
        bus.Write(0x6234, 0x22);
        bus.Write(0x8234, 0x33);
        bus.Write(0xB234, 0x44);
        bus.Write(0x7100, 0x0F);
        bus.Write(0x7101, 0x22);
        bus.Write(0x7102, 0xD8); // MOV CR3, EAX
        cpu.State.CsCache = new(8, 0, 0xFFFF, 0x9B, false, false, true);

        // Act
        var initialRead = cpu.LinearBus.Read(0x1234);
        Write32(bus, 0x2004, 0x6007);
        var staleCachedRead = cpu.LinearBus.Read(0x1234);

        cpu.State.EIP = 0x100;
        cpu.SetRegister("EAX", 0x1000);
        cpu.Step();
        var afterFirstReload = cpu.LinearBus.Read(0x1234);

        Write32(bus, 0x2004, 0x8007);
        var staleSecondRead = cpu.LinearBus.Read(0x1234);

        cpu.State.EIP = 0x100;
        cpu.SetRegister("EAX", 0x1000);
        cpu.Step();
        var afterSecondReload = cpu.LinearBus.Read(0x1234);

        cpu.State.EIP = 0x100;
        cpu.SetRegister("EAX", 0x9000);
        cpu.Step();
        var afterThirdReload = cpu.LinearBus.Read(0x1234);

        // Assert
        initialRead.Should().Be(0x11);
        staleCachedRead.Should().Be(0x11);
        afterFirstReload.Should().Be(0x22);
        staleSecondRead.Should().Be(0x22);
        afterSecondReload.Should().Be(0x33);
        afterThirdReload.Should().Be(0x44);
    }

    private static void WriteDescriptor(IBus bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        Write32(bus, address, (limit & 0xFFFF) | ((baseAddress & 0xFFFF) << 16));
        Write32(bus, address + 4, ((baseAddress >> 16) & 0xFF) | ((uint)access << 8)
            | (((limit >> 16) & 0xF) << 16) | ((uint)flags << 20) | (baseAddress & 0xFF000000));
    }

    private static void WriteGate(IBus bus, uint address, ushort selector, uint offset)
    {
        Write32(bus, address, (offset & 0xFFFF) | ((uint)selector << 16));
        Write32(bus, address + 4, (uint)0x8E << 8 | (offset & 0xFFFF0000));
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(bool user = false)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 0x80000001;
        cpu.State.CR3 = 0x1000;
        cpu.State.CS = (ushort)(user ? 3 : 8);
        Write32(bus, 0x1000, 0);
        return (cpu, bus);
    }

    private static void Map(Ram bus, uint directoryFlags, uint tableFlags)
    {
        Write32(bus, 0x1000, 0x2000 | directoryFlags | 1);
        Write32(bus, 0x2004, 0x5000 | tableFlags | 1);
    }

    private static uint Read32(IBus bus, uint address) => bus.Read(address)
        | ((uint)bus.Read(address + 1) << 8)
        | ((uint)bus.Read(address + 2) << 16)
        | ((uint)bus.Read(address + 3) << 24);

    private static void Write32(IBus bus, uint address, uint value)
    {
        for (var i = 0; i < 4; i++) bus.Write(address + (uint)i, (byte)(value >> (i * 8)));
    }

    private sealed class Ram : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }

    private sealed class WriteSpyBus(IBus inner) : IBus
    {
        public int WriteCount { get; private set; }
        public List<uint> WrittenAddresses { get; } = [];
        public byte Read(uint address) => inner.Read(address);
        public void Write(uint address, byte value)
        {
            WriteCount++;
            WrittenAddresses.Add(address);
            inner.Write(address, value);
        }
        public void ResetWrites()
        {
            WriteCount = 0;
            WrittenAddresses.Clear();
        }
    }
}
