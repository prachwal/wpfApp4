using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386Tests
{
    // Intel 80386 PRM 10.1 (flags, IDTR, DX, ET) and 10.2.3 (reset fetch):
    // https://www.read.seas.harvard.edu/~kohler/class/aosref/i386/s10_01.htm
    // https://pdos.csail.mit.edu/6.828/2016/readings/i386/s10_02.htm
    // CS=F000/base=FFFF0000/limit=FFFF: Intel386 DX datasheet 231630-011, table 2-7.
    [Fact]
    public void Reset_ShouldExpose386DxResetStateWithout387()
    {
        var cpu = Assert.IsAssignableFrom<ICpuCore>(Create());
        var core = Assert.IsType<Cpu80386>(cpu);

        cpu.Name.Should().Be("Intel 80386");
        core.GetRegister("CS").Should().Be(0xF000);
        core.GetRegister("EIP").Should().Be(0xFFF0);
        cpu.ProgramCounter.Should().Be(0xFFFFFFF0u);
        core.State.CsCache.Base.Should().Be(0xFFFF0000u);
        core.State.CsCache.Limit.Should().Be(0xFFFFu);
        core.State.CsCache.Default32Bit.Should().BeFalse();
        core.GetRegister("EFLAGS").Should().Be(2);
        core.GetRegister("DH").Should().Be(3);
        // PRM 10.1: ET=0 when no 387 is attached; PE/MP/EM/TS/PG are also cleared.
        core.GetRegister("CR0").Should().Be(0);
        core.State.IdtrBase.Should().Be(0);
        core.State.IdtrLimit.Should().Be(0x03FF);
        foreach (var segment in new[] { "DS", "ES", "SS", "FS", "GS" })
            core.GetRegister(segment).Should().Be(0);
        foreach (var cache in new[] { core.State.DsCache, core.State.EsCache, core.State.SsCache, core.State.FsCache, core.State.GsCache })
        {
            cache.Base.Should().Be(0);
            cache.Limit.Should().Be(0xFFFFu);
            cache.Default32Bit.Should().BeFalse();
        }
        cpu.TotalCycles.Should().Be(0);
        cpu.Halted.Should().BeFalse();
        core.Shutdown.Should().BeFalse();
    }

    [Theory]
    [InlineData("EAX", "AX")]
    [InlineData("EBX", "BX")]
    [InlineData("ECX", "CX")]
    [InlineData("EDX", "DX")]
    [InlineData("ESI", "SI")]
    [InlineData("EDI", "DI")]
    [InlineData("EBP", "BP")]
    [InlineData("ESP", "SP")]
    [InlineData("EIP", "IP")]
    public void WordAlias_ShouldPreserveUpperHalf(string extended, string word)
    {
        var cpu = Create();
        cpu.SetRegister(extended, 0x89ABCDEF);
        cpu.GetRegister(word).Should().Be(0xCDEF);

        cpu.SetRegister(word, 0x1234);
        cpu.GetRegister(extended).Should().Be(0x89AB1234);
        cpu.GetRegister(word).Should().Be(0x1234);
    }

    [Theory]
    [InlineData("EAX", "AL", "AH")]
    [InlineData("EBX", "BL", "BH")]
    [InlineData("ECX", "CL", "CH")]
    [InlineData("EDX", "DL", "DH")]
    public void ByteAliases_ShouldPreserveOtherBytes(string extended, string low, string high)
    {
        var cpu = Create();
        cpu.SetRegister(extended, 0x89ABCDEF);
        cpu.GetRegister(low).Should().Be(0xEF);
        cpu.GetRegister(high).Should().Be(0xCD);

        cpu.SetRegister(low, 0x12);
        cpu.GetRegister(extended).Should().Be(0x89ABCD12);
        cpu.SetRegister(high, 0x34);
        cpu.GetRegister(extended).Should().Be(0x89AB3412);
    }

    [Fact]
    public void Flags_ShouldKeep386BitsAndPreserveRfVmThroughWordAlias()
    {
        var cpu = Create();
        cpu.SetRegister("EFLAGS", uint.MaxValue);
        cpu.GetRegister("EFLAGS").Should().Be(0x00037FD7);
        cpu.SetRegister("FLAGS", 0);
        cpu.GetRegister("EFLAGS").Should().Be(0x00030002);
        cpu.SetRegister("EFLAGS", 0);
        cpu.GetRegister("EFLAGS").Should().Be(2);
    }

    [Fact]
    public void NearIpEdit_ShouldRetainResetBaseUntilCsReload()
    {
        var cpu = Create();
        cpu.SetRegister("IP", 0x1234);
        cpu.ProgramCounter.Should().Be(0xFFFF1234u);
        cpu.SetRegister("CS", 0xF000);
        cpu.ProgramCounter.Should().Be(0xF1234u);
    }

    [Fact]
    public void Reset_ShouldClearEditedStateAndLatchedInterrupts()
    {
        var cpu = Create();
        foreach (var register in cpu.Registers.ToArray()) cpu.SetRegister(register.Name, -1);
        cpu.State.CsCache = new(0xFFFF, 0xABCD0000, uint.MaxValue, 0x9B, true, true, true);
        cpu.State.GdtrBase = cpu.State.IdtrBase = uint.MaxValue;
        cpu.State.GdtrLimit = cpu.State.IdtrLimit = ushort.MaxValue;
        cpu.State.LdtrSelector = cpu.State.TrSelector = 0x28;
        cpu.State.LdtrCache = cpu.State.TrCache = cpu.State.CsCache;
        cpu.State.Halted = cpu.State.Shutdown = true;
        cpu.InterruptVector = 0x70;
        cpu.SetIrq(true);
        cpu.RaiseNmi();

        cpu.Reset();

        cpu.ProgramCounter.Should().Be(0xFFFFFFF0u);
        cpu.GetRegister("EFLAGS").Should().Be(2);
        cpu.GetRegister("CR0").Should().Be(0);
        cpu.GetRegister("EDX").Should().Be(0x0300); // Chosen stepping/undefined-bit policy, not a hardware guarantee.
        foreach (var name in new[] { "EAX", "EBX", "ECX", "ESI", "EDI", "EBP", "ESP", "CR2", "CR3", "DR0", "DR1", "DR2", "DR3", "DR6", "DR7", "TR6", "TR7" })
            cpu.GetRegister(name).Should().Be(0); // Deterministic policy for PRM-undefined registers.
        cpu.State.GdtrBase.Should().Be(0);
        cpu.State.IdtrBase.Should().Be(0);
        cpu.State.GdtrLimit.Should().Be(0);
        cpu.State.IdtrLimit.Should().Be(0x03FF);
        cpu.State.LdtrSelector.Should().Be(0);
        cpu.State.TrSelector.Should().Be(0);
        cpu.State.LdtrCache.Should().Be(default(Cpu80386SegmentCache));
        cpu.State.TrCache.Should().Be(default(Cpu80386SegmentCache));
        cpu.State.PendingMaskableInterrupt.Should().BeFalse();
        cpu.State.PendingNmi.Should().BeFalse();
        cpu.State.MaskableInterruptVector.Should().Be(0);
        cpu.InterruptVector.Should().Be(0);
        cpu.Halted.Should().BeFalse();
        cpu.Shutdown.Should().BeFalse();
    }

    [Fact]
    public void InterruptInputs_ShouldLatchNmiAndTrackIrqLevelWithoutDelivering()
    {
        var cpu = Create();
        cpu.InterruptVector = 0x20;
        cpu.SetIrq(true);
        cpu.State.PendingMaskableInterrupt.Should().BeTrue();
        cpu.State.MaskableInterruptVector.Should().Be(0x20);
        cpu.RaiseNmi();
        cpu.SetIrq(false);
        cpu.State.PendingMaskableInterrupt.Should().BeFalse();
        cpu.State.PendingNmi.Should().BeTrue();
        cpu.ProgramCounter.Should().Be(0xFFFFFFF0u);
    }

    [Fact]
    public void Debugger_ShouldExposeFullUnsignedRegistersAndRejectLaterCpuRegisters()
    {
        var cpu = Create();
        cpu.SetRegister("eax", uint.MaxValue);
        cpu.Registers.Should().Contain(new RegisterValue("EAX", uint.MaxValue, 32));
        Assert.Throws<ArgumentException>(() => cpu.GetRegister("CR4"));
        Assert.Throws<ArgumentException>(() => cpu.SetRegister("DR4", 0));
    }

    [Fact]
    public void HaltAndSnapshots_ShouldBehaveExplicitly()
    {
        var bus = new Mock<IBus>();
        bus.Setup(memory => memory.Read(It.IsAny<uint>())).Returns((byte)0xF4);
        var cpu = Assert.IsAssignableFrom<ICpuCore>(new Cpu80386(bus.Object, Mock.Of<IPortBus>()));
        cpu.Step().Halted.Should().BeTrue();
        cpu.Halted.Should().BeTrue();
        var snapshot = cpu.Capture();
        var restored = Assert.IsAssignableFrom<ICpuCore>(new Cpu80386(bus.Object, Mock.Of<IPortBus>()));
        restored.Restore(snapshot);
        restored.Halted.Should().BeTrue();
        cpu.ProgramCounter.Should().Be(0xFFFFFFF1u);
        cpu.TotalCycles.Should().Be(2);
    }

    private static Cpu80386 Create() => new(Mock.Of<IBus>(), Mock.Of<IPortBus>());
}
