using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486ControlTests
{
    [Theory]
    [InlineData(Cpu80386Model.I80386DX, 0x00040000u, 0u)]
    [InlineData(Cpu80386Model.I80486SX, 0x00040000u, 0x00040000u)]
    [InlineData(Cpu80386Model.I80486DX, 0x00040000u, 0x00040000u)]
    [InlineData(Cpu80386Model.I80486DX2, 0x00200000u, 0x00200000u)]
    public void Popfd_ShouldApplyFlagsAvailableOnTheSelectedModel(Cpu80386Model model, uint requestedFlag, uint expectedFlag)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("ESP", 0x8000);
        bus.Put(0x100, [0x66, 0x68, .. BitConverter.GetBytes(requestedFlag), 0x66, 0x9D]);

        cpu.Step();
        cpu.Step();

        (cpu.GetRegister("EFLAGS") & requestedFlag).Should().Be(expectedFlag);
    }

    [Theory]
    [InlineData(Cpu80386Model.I80386DX)]
    [InlineData(Cpu80386Model.I80486SX)]
    [InlineData(Cpu80386Model.I80486DX)]
    [InlineData(Cpu80386Model.I80486DX2)]
    public void Popfd_ShouldNotSetRfOnAnyModel(Cpu80386Model model)
    {
        var cpu = CreatePopfdCpu(model, requestedFlags: 0x00010000u).Cpu;

        cpu.Step();
        cpu.Step();

        (cpu.GetRegister("EFLAGS") & 0x00010000u).Should().Be(0u);
    }

    [Theory]
    [InlineData(Cpu80386Model.I80386DX)]
    [InlineData(Cpu80386Model.I80486SX)]
    [InlineData(Cpu80386Model.I80486DX)]
    [InlineData(Cpu80386Model.I80486DX2)]
    public void Popfd_ShouldPreserveVm(Cpu80386Model model)
    {
        var cpu = CreatePopfdCpu(model, requestedFlags: 0).Cpu;
        cpu.State.EFLAGS |= 0x00020000u;

        cpu.Step();
        cpu.Step();

        (cpu.GetRegister("EFLAGS") & 0x00020000u).Should().Be(0x00020000u);
    }

    [Theory]
    [InlineData(Cpu80386Model.I80386DX, 0x00020000u)]
    [InlineData(Cpu80386Model.I80486SX, 0x00020000u)]
    [InlineData(Cpu80386Model.I80486DX, 0x00020000u)]
    [InlineData(Cpu80386Model.I80486DX2, 0x00220000u)]
    public void Popf_ShouldPreserveFlagsAboveBit15(Cpu80386Model model, uint expectedHighFlags)
    {
        var (cpu, bus) = CreatePopfdCpu(model, requestedFlags: 0);
        cpu.State.EFLAGS |= expectedHighFlags;
        bus.Put(0x100, [0x9D]);

        cpu.Step();

        (cpu.GetRegister("EFLAGS") & 0x00230000u).Should().Be(expectedHighFlags);
    }

    [Theory]
    [InlineData(0x80000000u)]
    [InlineData(0x20000000u)]
    public void WriteCr0_ShouldRaiseGeneralProtectionForIllegal486Combinations(uint value)
    {
        var cpu = new Cpu80386(new FlatBus(), new NullPorts(), Cpu80386Model.I80486DX);

        var fault = Assert.Throws<Cpu80386FaultException>(() => cpu.SetRegister("CR0", value));

        fault.Vector.Should().Be(13);
        fault.ErrorCode.Should().Be(0);
    }

    [Fact]
    public void Cr3_ShouldPreservePwtAndPcdOn486()
    {
        var cpu = new Cpu80386(new FlatBus(), new NullPorts(), Cpu80386Model.I80486DX);

        cpu.SetRegister("CR3", 0x12345018);

        cpu.GetRegister("CR3").Should().Be(0x12345018);
    }

    [Theory]
    [InlineData("TR3", 0xD8)]
    [InlineData("TR4", 0xE0)]
    [InlineData("TR5", 0xE8)]
    public void MovToAndFromTestRegister_ShouldWorkOn486(string register, byte modRm)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("EAX", 0x12345678);
        bus.Put(0x100, [0x0F, 0x26, modRm]); // MOV TRn,EAX

        cpu.Step();

        cpu.GetRegister(register).Should().Be(0x12345678);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("EAX", 0);
        bus.Put(0x100, [0x0F, 0x24, modRm]); // MOV EAX,TRn
        cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0x12345678);
    }

    [Fact]
    public void MovTestRegister3_ShouldRaiseUdOn386()
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        bus.Put(0x100, [0x0F, 0x24, 0xD8]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Theory]
    [InlineData(0xD8)] // TR3
    [InlineData(0xE0)] // TR4
    [InlineData(0xE8)] // TR5
    public void MovTestRegisters_ShouldRaiseGeneralProtectionAtCpl3(byte modRm)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.State.CR0 |= 1;
        cpu.State.CS = 0x1B;
        cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.ProtectedModeEntryCplZero = false;
        cpu.State.EIP = 0x100;
        bus.Put(0x100, [0x0F, 0x24, modRm]); // MOV EAX,TRn

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
    }

    [Fact]
    public void MovTestRegister2_ShouldRaiseUdOn486()
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0);
        cpu.State.EIP = 0x100;
        bus.Put(0x100, [0x0F, 0x24, 0xD0]); // MOV EAX,TR2 (reserved)

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;

        public void Put(uint address, byte[] bytes)
        {
            for (var index = 0; index < bytes.Length; index++) _memory[address + (uint)index] = bytes[index];
        }
    }

    private static (Cpu80386 Cpu, FlatBus Bus) CreatePopfdCpu(Cpu80386Model model, uint requestedFlags)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("ESP", 0x8000);
        bus.Put(0x100, [0x66, 0x68, .. BitConverter.GetBytes(requestedFlags), 0x66, 0x9D]);
        return (cpu, bus);
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
