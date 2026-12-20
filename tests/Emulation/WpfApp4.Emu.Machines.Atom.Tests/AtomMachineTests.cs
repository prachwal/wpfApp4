using FluentAssertions;
using Xunit;
using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public class AtomMachineTests
{
    [Fact]
    public void NamedTapLoadsThroughRom()
    {
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(basicPath)) return;
        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(basicPath));
        for (int i = 0; i < 60; i++) machine.StepFrame();
        void Key(PcKey key, PcKeyModifiers modifiers = PcKeyModifiers.None)
        {
            machine.SetPcKey(key, modifiers, true);
            for (int i = 0; i < 4; i++) machine.StepFrame();
            machine.SetPcKey(key, modifiers, false);
            for (int i = 0; i < 4; i++) machine.StepFrame();
        }
        Key(PcKey.D8, PcKeyModifiers.Shift);
        foreach (PcKey key in new[] { PcKey.L, PcKey.O, PcKey.A, PcKey.D, PcKey.Space }) Key(key);
        Key(PcKey.D2, PcKeyModifiers.Shift);
        foreach (PcKey key in new[] { PcKey.T, PcKey.E, PcKey.S, PcKey.T }) Key(key);
        Key(PcKey.D2, PcKeyModifiers.Shift);
        Key(PcKey.Enter);
        byte[] image = [.. "TEST"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0x30, 0x00, 0x30, 6, 0, 0xA9, 0x42, 0x8D, 0x00, 0x06, 0x60];
        machine.Bus.Cassette.Load(image, false);
        machine.Bus.Cassette.Play();
        Key(PcKey.Space);
        for (int i = 0; i < 600; i++) machine.StepFrame();
        string screen = new(Enumerable.Range(0x8000, 512).Select(a =>
        {
            byte v = (byte)(machine.Bus.Peek((ushort)a) & 0x3F);
            return v is >= 1 and <= 26 ? (char)('A' + v - 1) : v is >= 0x20 and <= 0x3F ? (char)v : '.';
        }).ToArray());
        Assert.True(new byte[] { 0xA9, 0x42, 0x8D, 0x00, 0x06, 0x60 }.SequenceEqual(
            Enumerable.Range(0x3000, 6).Select(a => machine.Bus.Peek((ushort)a))),
            $"PC={machine.Cpu.ProgramCounter:X4} tape={machine.Bus.Cassette.Capture().Index} screen={screen}");
        machine.Cpu.SetRegister("PC", 0x3000);
        machine.Machine.Run(12, CancellationToken.None);
        Assert.Equal(0x42, machine.Bus.Peek(0x0600));
    }

    [Fact]
    public void CreateAndResetWorksCorrectly()
    {
        var machine = AtomMachine.Create();
        machine.Should().NotBeNull();
        AtomMachine.Name.Should().Be("Acorn Atom");

        machine.Reset();
        machine.Machine.TotalCpuCycles.Should().Be(0);
    }

    [Fact]
    public void BusMemoryReadWriteWorksCorrectly()
    {
        var bus = new AtomBus();
        bus.Poke(0x0100, 0x42);
        bus.Peek(0x0100).Should().Be(0x42);
    }

    [Theory]
    [InlineData(0x1FFF, false)]
    [InlineData(0x2000, true)]
    [InlineData(0x27FF, true)]
    [InlineData(0x2800, false)]
    [InlineData(0x3BFF, false)]
    [InlineData(0x3C00, true)]
    [InlineData(0x3FFF, true)]
    [InlineData(0x4000, false)]
    public void DiskPackMapsRamOn2kProfile(ushort address, bool mapped)
    {
        var bus = new AtomBus(AtomBus.Atom2kProfile);
        Assert.Equal(0xFF, bus.Peek(address));
        bus.AttachDiskController(new byte[0x1000]);
        Assert.Equal(0x1400, bus.RamSize);
        bus.Poke(address, 0x42);

        var snapshot = bus.CaptureState();
        bus.Reset();
        Assert.Equal(mapped ? 0x42 : 0xFF, bus.Peek(address));
        bus.DetachDiskController();
        Assert.Equal(0x0800, bus.RamSize);
        Assert.Equal(0xFF, bus.Peek(address));
        bus.RestoreState(snapshot);
        Assert.Equal(mapped ? 0x42 : 0xFF, bus.Peek(address));
    }

    [Fact]
    public void DiskPackPreservesExistingRamOn32kProfile()
    {
        var bus = new AtomBus();
        bus.Poke(0x2000, 0x42);
        bus.Poke(0x3C00, 0x43);
        bus.AttachDiskController(new byte[0x1000]);
        Assert.Equal(0x8000, bus.RamSize);
        Assert.Equal(0x42, bus.Peek(0x2000));
        Assert.Equal(0x43, bus.Peek(0x3C00));
        bus.DetachDiskController();
        Assert.Equal(0x42, bus.Peek(0x2000));
        Assert.Equal(0x43, bus.Peek(0x3C00));
    }

    [Fact]
    public void SetKeyTypesIntoAtomBasicWithRom()
    {
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(basicPath))
        {
            return;
        }

        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(basicPath));
        for (int i = 0; i < 60; i++) machine.StepFrame();

        foreach (var k in new[] { "P", "R", "I", "N", "T", "SPACE", "D1", "D2" })
        {
            machine.SetKey(k, true);
            for (int i = 0; i < 4; i++) machine.StepFrame();
            machine.SetKey(k, false);
            for (int i = 0; i < 4; i++) machine.StepFrame();
        }

        var sb = new System.Text.StringBuilder();
        for (ushort a = 0x8000; a < 0x8080; a++)
        {
            byte v = (byte)(machine.Bus.Peek(a) & 0x3F);
            sb.Append(v is >= 1 and <= 26 ? (char)('A' + v - 1) : v is >= 0x20 and <= 0x3F ? (char)v : '.');
        }
        sb.ToString().Should().Contain("PRINT 12");
    }

    [Fact]
    public void SetKeyBackspaceDeletesLastCharacterWithRom()
    {
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(basicPath))
        {
            return;
        }

        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(basicPath));
        for (int i = 0; i < 60; i++) machine.StepFrame();

        foreach (var k in new[] { "A", "B", "BACK" })
        {
            machine.SetKey(k, true);
            for (int i = 0; i < 4; i++) machine.StepFrame();
            machine.SetKey(k, false);
            for (int i = 0; i < 4; i++) machine.StepFrame();
        }

        var line1 = new string(Enumerable.Range(0x8040, 8).Select(a =>
        {
            byte v = (byte)(machine.Bus.Peek((ushort)a) & 0x3F);
            return v is >= 1 and <= 26 ? (char)('A' + v - 1) : v is >= 0x20 and <= 0x3F ? (char)v : '.';
        }).ToArray());
        line1.Should().StartWith(">A ");
    }
}
