using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386SnapshotTests
{
    [Fact]
    public void CaptureRestore_ShouldRoundTripArchitecturalAndHiddenState()
    {
        var (cpu, bus) = Create([0x90]);
        cpu.Step();
        cpu.InterruptVector = 0x21; cpu.SetIrq(true); cpu.RaiseNmi();
        var state = cpu.State;
        state.EAX = 0x12345678; state.EBX = 0x23456789; state.ECX = 0x3456789A; state.EDX = 0x456789AB;
        state.ESI = 0x56789ABC; state.EDI = 0x6789ABCD; state.EBP = 0x789ABCDE; state.ESP = 0x89ABCDEF;
        state.EIP = 0xFEDCBA98; state.EFLAGS = 0x00037FD5;
        state.CS = 0x1234; state.DS = 0x2345; state.ES = 0x3456; state.SS = 0x4567; state.FS = 0x5678; state.GS = 0x6789;
        state.CsCache = new(0x1234, 0x10000000, 0xFFFFFFFF, 0x9B, true, true, true);
        state.DsCache = new(0x2345, 0x20000000, 0x12345678, 0x93, false, false, true);
        state.EsCache = new(0x3456, 0x30000000, 0x87654321, 0x93, true, false, true);
        state.SsCache = new(0x4567, 0x40000000, 0x00FFFFFF, 0x93, false, true, true);
        state.FsCache = new(0x5678, 0x50000000, 0x000FFFFF, 0x93, true, true, true);
        state.GsCache = new(0x6789, 0x60000000, 0x0000FFFF, 0x93, false, false, false);
        state.CR0 = 0x80000010; state.CR2 = 0xAABBCCDD; state.CR3 = 0x12345000;
        state.DR0 = 1; state.DR1 = 2; state.DR2 = 3; state.DR3 = 4; state.DR6 = 6; state.DR7 = 7;
        state.TR6 = 0x11223344; state.TR7 = 0x55667788;
        state.GdtrBase = 0x11110000; state.GdtrLimit = 0x1234; state.IdtrBase = 0x22220000; state.IdtrLimit = 0x2345;
        state.LdtrSelector = 0x3456; state.TrSelector = 0x4567;
        state.LdtrCache = new(0x3456, 0x70000000, 0x1000, 0x82, false, false, true);
        state.TrCache = new(0x4567, 0x80000000, 0x2000, 0x89, false, false, true);
        state.Halted = true; state.Shutdown = true;
        var expectedState = JsonSerializer.Serialize(state);
        var snapshot = cpu.Capture();
        snapshot.CpuName.Should().Be(cpu.Name); snapshot.FormatVersion.Should().Be(1);

        var restored = new Cpu80386(bus, new TestPorts());
        restored.Restore(snapshot);
        JsonSerializer.Serialize(restored.State).Should().Be(expectedState);
        restored.TotalCycles.Should().Be(cpu.TotalCycles);
        restored.InterruptVector.Should().Be(0x21);
        restored.Halted.Should().BeTrue(); restored.Shutdown.Should().BeTrue();
    }

    [Fact]
    public void CaptureRestore_ShouldResumeRepFromTheSavedElementBoundary()
    {
        var (cpu, bus) = Create([0xF3, 0x67, 0x66, 0xA5]);
        cpu.SetRegister("ESI", 0x1000); cpu.SetRegister("EDI", 0x2000); cpu.SetRegister("ECX", 2);
        bus.Put(0x1000, 0x12345678); bus.Put(0x1004, 0x9ABCDEF0);
        cpu.StepSlice();
        cpu.IsInstructionSliceContinuation.Should().BeTrue(); cpu.GetRegister("EIP").Should().Be(0x100);
        bus.Value(0x2000).Should().Be(0x12345678);
        var snapshot = cpu.Capture();
        var restored = new Cpu80386(bus, new TestPorts()); restored.Restore(snapshot);
        restored.IsInstructionSliceContinuation.Should().BeTrue();
        JsonSerializer.Serialize(restored.State).Should().Be(JsonSerializer.Serialize(cpu.State));

        var originalResult = cpu.StepSlice(); var restoredResult = restored.StepSlice();
        restoredResult.Should().Be(originalResult);
        JsonSerializer.Serialize(restored.State).Should().Be(JsonSerializer.Serialize(cpu.State));
        restored.IsInstructionSliceContinuation.Should().BeFalse();
        bus.Value(0x2004).Should().Be(0x9ABCDEF0);
    }

    [Fact]
    public void CaptureRestore_ShouldPreserveStiInterruptShadow()
    {
        var (cpu, bus) = Create([0xFB, 0xB8, 0x34, 0x12, 0xB8, 0x78, 0x56]);
        cpu.InterruptVector = 0x20; cpu.SetIrq(true);
        bus.Put(0x80, 0x300); bus.Put(0x82, 0x4000);
        cpu.Step();
        var restored = new Cpu80386(bus, new TestPorts()); restored.Restore(cpu.Capture());
        cpu.Step(); restored.Step();
        cpu.GetRegister("AX").Should().Be(0x1234); restored.GetRegister("AX").Should().Be(0x1234);
        cpu.Step(); restored.Step();
        cpu.GetRegister("EIP").Should().Be(0x300); restored.GetRegister("EIP").Should().Be(0x300);
        JsonSerializer.Serialize(restored.State).Should().Be(JsonSerializer.Serialize(cpu.State));
    }

    [Fact]
    public void Restore_ShouldRejectOtherCpuNamesAndFormatVersions()
    {
        var (cpu, _) = Create([0x90]);
        Action other = () => cpu.Restore(new CpuSnapshot("Intel 80286", 1, []));
        Action version = () => cpu.Restore(new CpuSnapshot(cpu.Name, 2, []));
        other.Should().Throw<ArgumentException>(); version.Should().Throw<ArgumentException>();
    }

    private static (Cpu80386 Cpu, TestBus Bus) Create(byte[] code)
    {
        var bus = new TestBus(); var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0); cpu.SetRegister("EIP", 0x100); cpu.SetRegister("SP", 0x8000);
        bus.Program(code);
        return (cpu, bus);
    }

    private sealed class TestBus : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
        public void Program(byte[] code) { uint address = 0x100; foreach (var value in code) Write(address++, value); }
        public void Put(uint address, uint value) { for (var i = 0; i < 4; i++) Write(address + (uint)i, (byte)(value >> (8 * i))); }
        public uint Value(uint address) => (uint)(Read(address) | (Read(address + 1) << 8) | (Read(address + 2) << 16) | (Read(address + 3) << 24));
    }

    private sealed class TestPorts : IPortBus
    {
        public byte In(ushort port) => 0;
        public void Out(ushort port, byte value) { }
    }
}
