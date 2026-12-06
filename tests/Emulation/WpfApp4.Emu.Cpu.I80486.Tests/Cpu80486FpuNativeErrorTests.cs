using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486FpuNativeErrorTests
{
    [Fact]
    public void Wait_ShouldRaiseNativeMathFaultOn486WhenNeIsSet()
    {
        var (cpu, fpu, _) = Create(Cpu80386Model.I80486DX, 0x20);
        fpu.RaiseError();

        cpu.Step();

        cpu.LastFaultVector.Should().Be(16);
    }

    [Fact]
    public void Wait_ShouldNotRaiseNativeMathFaultOn386()
    {
        var (cpu, fpu, _) = Create(Cpu80386Model.I80386DX, 0);
        fpu.RaiseError();

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void Fnclex_ShouldClearPendingNativeErrorBeforeWait()
    {
        var (cpu, fpu, bus) = Create(Cpu80386Model.I80486DX, 0x20);
        fpu.RaiseError();
        bus.Write(0x100, 0xDB);
        bus.Write(0x101, 0xE2);
        bus.Write(0x102, 0x9B);

        cpu.Step();
        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        fpu.Executed.Should().Be(1);
    }

    [Fact]
    public void Fninit_ShouldClearPendingNativeErrorBeforeWait()
    {
        var (cpu, fpu, bus) = Create(Cpu80386Model.I80486DX, 0x20);
        fpu.RaiseError();
        bus.Write(0x100, 0xDB);
        bus.Write(0x101, 0xE3); // FNINIT
        bus.Write(0x102, 0x9B); // FWAIT

        cpu.Step();
        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        fpu.Executed.Should().Be(1);
    }

    [Fact]
    public void DeviceNotAvailable_ShouldTakePrecedenceOverPendingNativeMathFault()
    {
        var (cpu, fpu, bus) = Create(Cpu80386Model.I80486DX, 0x28); // NE=1, TS=1
        fpu.RaiseError();
        bus.Write(0x100, 0xD9);
        bus.Write(0x101, 0xE8); // FLD1 (waiting ESC)

        cpu.Step();

        cpu.LastFaultVector.Should().Be(7); // #NM before #MF
        fpu.Executed.Should().Be(0);

        // Clearing TS must still deliver the deferred #MF on the next waiting FPU op.
        cpu.State.CR0 = 0x20;
        cpu.State.EIP = 0x100;
        cpu.Step();

        cpu.LastFaultVector.Should().Be(16);
    }

    [Fact]
    public void Fnsave_ShouldClearPendingNativeErrorBeforeWait()
    {
        var (cpu, fpu, bus) = Create(Cpu80386Model.I80486DX, 0x20);
        fpu.RaiseError();
        bus.Write(0x100, 0xDD);
        bus.Write(0x101, 0x30); // FNSAVE [EAX]
        bus.Write(0x102, 0x9B); // FWAIT

        cpu.Step();
        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        fpu.Executed.Should().Be(1);
    }

    [Fact]
    public void SxWithoutCoprocessor_ShouldRaiseDeviceNotAvailableWhenEmIsSet()
    {
        var (cpu, _, bus) = Create(Cpu80386Model.I80486SX, 0x04);
        bus.Write(0x100, 0xD9);
        bus.Write(0x101, 0xE8); // FLD1

        cpu.Step();

        cpu.LastFaultVector.Should().Be(7);
    }

    private static (Cpu80386 Cpu, FakeCoprocessor Fpu, FlatBus Bus) Create(Cpu80386Model model, uint cr0)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.State.CR0 = cr0;
        cpu.State.CS = 0;
        cpu.State.CsCache = new(0, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.EIP = 0x100;
        bus.Write(0x100, 0x9B);
        var fpu = new FakeCoprocessor();
        cpu.AttachCoprocessor(fpu);
        return (cpu, fpu, bus);
    }

    private sealed class FakeCoprocessor : ICoprocessor8087
    {
        public event Action? UnmaskedErrorRaised;
        public bool Busy => false;
        public int Executed { get; private set; }
        public void RaiseError() => UnmaskedErrorRaised?.Invoke();
        public void Reset() { }
        public void Execute(byte esc, byte modrm, RmOperand operand) => Executed++;
        public int DrainBusyCycles() => 0;
        public void Elapse(int cycles) { }
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
