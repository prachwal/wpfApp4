using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486SnapshotTests
{
    [Fact]
    public void CaptureRestore_ShouldPreserve486ModelFlagsAndTestRegisters()
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.State.EFLAGS = 0x40002;
        cpu.State.CR0 = 0xE005003F;
        cpu.State.TR3 = 0x12345678;
        cpu.State.TR4 = 0x23456789;
        cpu.State.TR5 = 0x3456789A;

        var restored = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        restored.Restore(cpu.Capture());

        restored.Model.Should().Be(Cpu80386Model.I80486DX);
        restored.GetRegister("EFLAGS").Should().Be(0x40002);
        restored.GetRegister("CR0").Should().Be(0xE005003F);
        restored.GetRegister("TR3").Should().Be(0x12345678);
        restored.GetRegister("TR4").Should().Be(0x23456789);
        restored.GetRegister("TR5").Should().Be(0x3456789A);
        restored.State.EFLAGS = 0x40002;
        (restored.GetRegister("EFLAGS") & 0x40000).Should().Be(0x40000);
    }

    [Fact]
    public void Restore_ShouldTreatMissingModelFieldAsLegacy386Snapshot()
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts());
        var payload = JsonNode.Parse(cpu.Capture().State)!;
        payload.AsObject().Remove("Model");
        payload.AsObject().Remove("RawEflags");
        var legacy = new CpuSnapshot("Intel 80386", 1, JsonSerializer.SerializeToUtf8Bytes(payload));

        var restored = new Cpu80386(bus, new NullPorts());
        restored.Restore(legacy);

        restored.Model.Should().Be(Cpu80386Model.I80386DX);
        restored.State.EflagsMask.Should().Be(0x00037FD5);
    }

    [Fact]
    public void Restore_ShouldRejectSnapshotFromDifferentCpuModel()
    {
        var bus = new FlatBus();
        var snapshot = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486SX).Capture();
        var target = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);

        Assert.Throws<ArgumentException>(() => target.Restore(snapshot));
    }

    [Fact]
    public void CaptureRestore_ShouldPreservePendingNativeFpuError()
    {
        var sourceBus = new FlatBus();
        var source = new Cpu80386(sourceBus, new NullPorts(), Cpu80386Model.I80486DX);
        source.State.CR0 = 0x20;
        source.SetRegister("CS", 0);
        source.State.CsCache = new(0, 0, 0xFFFFF, 0x9B, true, true, true);
        source.State.ProtectedModeEntryCplZero = true;
        source.State.EIP = 0x100;
        sourceBus.Write(0x100, 0x9B); // FWAIT
        var sourceFpu = new FakeCoprocessor();
        source.AttachCoprocessor(sourceFpu);
        sourceFpu.RaiseError();
        var snapshot = source.Capture();
        Encoding.UTF8.GetString(snapshot.State).Should().Contain("\"PendingNativeFpuError\":true");

        var target = new Cpu80386(sourceBus, new NullPorts(), Cpu80386Model.I80486DX);
        target.AttachCoprocessor(new FakeCoprocessor());
        target.Restore(snapshot);
        (target.State.CR0 & 0x20).Should().Be(0x20u);
        target.State.EIP.Should().Be(0x100u);
        Encoding.UTF8.GetString(target.Capture().State).Should().Contain("\"PendingNativeFpuError\":true");
    }

    private sealed class FlatBus : IBus
    {
        public byte Read(uint address) => 0;
        public void Write(uint address, byte value) { }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private sealed class FakeCoprocessor : ICoprocessor8087
    {
        public event Action? UnmaskedErrorRaised;
        public bool Busy => false;
        public void RaiseError() => UnmaskedErrorRaised?.Invoke();
        public void Reset() { }
        public void Execute(byte esc, byte modrm, RmOperand operand) { }
        public int DrainBusyCycles() => 0;
        public void Elapse(int cycles) { }
    }
}
