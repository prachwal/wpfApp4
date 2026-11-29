using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M6809;

namespace WpfApp4.Emu.Cpu.M6809.Tests;

public sealed class Cpu6809Tests
{
    [Fact]
    public void ResetAndArithmetic_ShouldUseBigEndianVectorsAndSetFlags()
    {
        var (cpu, _) = Create(0x86, 0x7F, 0x8B, 0x01);

        cpu.ProgramCounter.Should().Be(0x1000);
        cpu.Step().Cycles.Should().Be(2);
        cpu.Step().Cycles.Should().Be(2);

        cpu.GetRegister("A").Should().Be(0x80);
        (cpu.GetRegister("CC") & 0x0A).Should().Be(0x0A); // N and V
    }

    [Fact]
    public void SubdAndAddd_ShouldUseDifferentOperationsAndFlags()
    {
        var (subtract, _) = Create(0x83, 0xFF, 0xB4); // SUBD #$FFB4
        subtract.SetRegister("D", 0x0008);

        subtract.Step().Cycles.Should().Be(4);
        subtract.GetRegister("D").Should().Be(0x0054);
        (subtract.GetRegister("CC") & 0x0D).Should().Be(0x01); // borrow sets C

        var (add, _) = Create(0xC3, 0xFF, 0xB4); // ADDD #$FFB4
        add.SetRegister("D", 0x0008);

        add.Step().Cycles.Should().Be(4);
        add.GetRegister("D").Should().Be(0xFFBC);
        (add.GetRegister("CC") & 0x0D).Should().Be(0x08); // N set
    }

    [Fact]
    public void IndexedFiveBitOffset_ShouldSignExtendAndChargeOneCycle()
    {
        var (cpu, bus) = Create(0x8E, 0x20, 0x00, 0x30, 0x1F, 0xA6, 0x84);
        bus.Write(0x1FFF, 0x42);

        cpu.Step().Cycles.Should().Be(3); // LDX immediate
        cpu.Step().Cycles.Should().Be(5); // LEAX -1,X
        cpu.Step().Cycles.Should().Be(4); // LDA ,X

        cpu.GetRegister("X").Should().Be(0x1FFF);
        cpu.GetRegister("A").Should().Be(0x42);
    }

    [Fact]
    public void Irq_ShouldStackFullFrameAndRtiShouldRestoreIt()
    {
        var (cpu, bus) = Create(0x12);
        bus.Write(0xFFF8, 0x11);
        bus.Write(0xFFF9, 0x00);
        bus.Write(0x1100, 0x3B);
        cpu.SetRegister("S", 0x3000);
        cpu.SetRegister("CC", 0);
        cpu.SetIrq(true);

        cpu.Step().Cycles.Should().Be(19);
        cpu.ProgramCounter.Should().Be(0x1100);
        cpu.Step().Cycles.Should().Be(15);

        cpu.ProgramCounter.Should().Be(0x1000);
        cpu.GetRegister("S").Should().Be(0x3000);
    }

    [Fact]
    public void PshsAndPuls_ShouldRoundTripAccumulatorRegisters()
    {
        var (cpu, _) = Create(0x34, 0x06, 0x35, 0x06);
        cpu.SetRegister("S", 0x3000);
        cpu.SetRegister("A", 0x12);
        cpu.SetRegister("B", 0x34);

        cpu.Step().Cycles.Should().Be(7);
        cpu.GetRegister("S").Should().Be(0x2FFE);
        cpu.SetRegister("A", 0);
        cpu.SetRegister("B", 0);
        cpu.Step().Cycles.Should().Be(7);

        cpu.GetRegister("A").Should().Be(0x12);
        cpu.GetRegister("B").Should().Be(0x34);
        cpu.GetRegister("S").Should().Be(0x3000);
    }

    [Fact]
    public void Firq_ShouldStackShortFrameAndRtiShouldRestoreIt()
    {
        var (cpu, bus) = Create(0x12);
        bus.Write(0xFFF6, 0x11);
        bus.Write(0xFFF7, 0x00);
        bus.Write(0x1100, 0x3B);
        cpu.SetRegister("S", 0x3000);
        cpu.SetRegister("CC", 0);
        cpu.SetFirq(true);

        cpu.Step().Cycles.Should().Be(10);
        cpu.ProgramCounter.Should().Be(0x1100);
        cpu.GetRegister("S").Should().Be(0x2FFD);
        cpu.Step().Cycles.Should().Be(6);

        cpu.ProgramCounter.Should().Be(0x1000);
        cpu.GetRegister("S").Should().Be(0x3000);
    }

    [Fact]
    public void Nmi_ShouldWaitForStackInitializationAndStackFullFrame()
    {
        var (cpu, bus) = Create(0x12);
        bus.Write(0xFFFC, 0x12);
        bus.Write(0xFFFD, 0x00);
        bus.Write(0x1200, 0x3B);
        cpu.RaiseNmi();
        cpu.Step().Cycles.Should().Be(2);
        cpu.ProgramCounter.Should().Be(0x1001);

        cpu.SetRegister("S", 0x3000);
        cpu.RaiseNmi();
        cpu.Step().Cycles.Should().Be(19);
        cpu.ProgramCounter.Should().Be(0x1200);
        cpu.Step().Cycles.Should().Be(15);

        cpu.ProgramCounter.Should().Be(0x1001);
        cpu.GetRegister("S").Should().Be(0x3000);
    }

    [Fact]
    public void Cwai_ShouldStackOnceAndWaitForInterrupt()
    {
        var (cpu, bus) = Create(0x3C, 0x00, 0x12);
        bus.Write(0xFFF8, 0x11);
        bus.Write(0xFFF9, 0x00);
        bus.Write(0x1100, 0x3B);
        cpu.SetRegister("S", 0x3000);

        cpu.Step().Cycles.Should().Be(20);
        var stackedS = cpu.GetRegister("S");
        cpu.Step().Cycles.Should().Be(1);
        cpu.ProgramCounter.Should().Be(0x1002);
        cpu.GetRegister("S").Should().Be(stackedS);
        cpu.SetIrq(true);
        cpu.Step().Cycles.Should().Be(7);
        cpu.ProgramCounter.Should().Be(0x1100);
        cpu.GetRegister("S").Should().Be(stackedS);
        cpu.Step().Cycles.Should().Be(15);
        cpu.ProgramCounter.Should().Be(0x1002);
    }

    [Fact]
    public void Sync_ShouldWaitAndReleaseOnMaskedIrq()
    {
        var (cpu, _) = Create(0x13, 0x12);

        cpu.Step().Cycles.Should().Be(4);
        cpu.Step().Cycles.Should().Be(1);
        cpu.ProgramCounter.Should().Be(0x1001);
        cpu.SetIrq(true);
        cpu.Step().Cycles.Should().Be(2);
        cpu.ProgramCounter.Should().Be(0x1002);
    }

    [Fact]
    public void Step_ShouldNotAllocate()
    {
        var (cpu, bus) = Create();
        Array.Fill(bus.Memory, (byte)0x12);
        for (var i = 0; i < 4; i++) cpu.Step();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) cpu.Step();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.Should().Be(0);
    }

    [Fact]
    public void Snapshot_ShouldRestoreRegistersInterruptsAndCycleCount()
    {
        var (cpu, _) = Create(0x86, 0x2A, 0x12);
        cpu.Step();
        var snapshot = cpu.Capture();
        cpu.SetIrq(true);
        cpu.Step();

        cpu.Restore(snapshot);

        cpu.GetRegister("A").Should().Be(0x2A);
        cpu.ProgramCounter.Should().Be(0x1002);
        cpu.TotalCycles.Should().Be(2);
        cpu.Step().Cycles.Should().Be(2);
        cpu.ProgramCounter.Should().Be(0x1003);
    }

    private static (Cpu6809 Cpu, TestBus Bus) Create(params byte[] program)
    {
        var bus = new TestBus();
        bus.Write(0xFFFE, 0x10);
        bus.Write(0xFFFF, 0x00);
        for (var i = 0; i < program.Length; i++) bus.Write((uint)(0x1000 + i), program[i]);
        return (new Cpu6809(bus), bus);
    }

    private sealed class TestBus : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(uint address) => Memory[(ushort)address];
        public void Write(uint address, byte value) => Memory[(ushort)address] = value;
    }
}
