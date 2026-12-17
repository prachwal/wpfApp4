using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20Rs232BindingTests
{
    [Fact]
    public void Vic20MachineAdvancesRs232ReceiveWithCpuCycles()
    {
        var built = CreateMachine();
        var bus = Assert.IsType<Vic20Bus>(built.Machine.Bus);
        var port = Assert.IsAssignableFrom<IUserPort>(built.Devices["userport"]);
        var endpoint = Assert.IsType<SerialHostEndpoint>(built.Devices["rs232"]);
        bus.Write(0x0299, 100);
        Assert.True(endpoint.TryEnqueueInput(0x00));

        built.Machine.Run(1, CancellationToken.None);

        Assert.Equal(0, port.PortBPins & 0x01);
    }

    [Fact]
    public void HostByteIsClockedOntoPb0AndCb1()
    {
        var built = CreateMachine();
        var bus = Assert.IsType<Vic20Bus>(built.Machine.Bus);
        var port = Assert.IsAssignableFrom<IUserPort>(built.Devices["userport"]);
        var endpoint = Assert.IsType<SerialHostEndpoint>(built.Devices["rs232"]);
        using var binding = new Vic20Rs232Binding(bus, (Vic20UserPortAdapter)port, endpoint,
            (int)built.Machine.Timing.CpuClockHz);
        bus.Write(0x0299, 8);
        Assert.True(endpoint.TryEnqueueInput(0xA5));

        binding.Advance(0);
        Assert.Equal(0, port.PortBPins & 0x01);
        Assert.False(port.Flag2PinHigh);
        Assert.NotEqual(0, bus.Via1.Peek(13) & 0x10);

        binding.Advance(1);
        Assert.False(port.Flag2PinHigh);
        binding.Advance(6);
        Assert.Equal(0, port.PortBPins & 0x01);
        Assert.False(port.Flag2PinHigh);
        binding.Advance(1);
        Assert.NotEqual(0, port.PortBPins & 0x01);
        Assert.True(port.Flag2PinHigh);
    }

    [Fact]
    public void Via1Cb2TransmitWaveformIsSentToHostEndpoint()
    {
        var built = CreateMachine();
        var bus = Assert.IsType<Vic20Bus>(built.Machine.Bus);
        var port = Assert.IsAssignableFrom<IUserPort>(built.Devices["userport"]);
        var endpoint = Assert.IsType<SerialHostEndpoint>(built.Devices["rs232"]);
        using var binding = new Vic20Rs232Binding(bus, (Vic20UserPortAdapter)port, endpoint,
            (int)built.Machine.Timing.CpuClockHz);
        var output = new List<byte>();
        endpoint.OutputByte += output.Add;
        bus.Write(0x0299, 8);
        binding.Advance(0);
        SetCb2(bus, true);
        SetCb2(bus, false);
        binding.Advance(4);

        const byte sent = 0x53;
        for (var bit = 0; bit < 8; bit++)
        {
            SetCb2(bus, (sent & (1 << bit)) != 0);
            binding.Advance(8);
        }
        SetCb2(bus, true);
        binding.Advance(8);

        Assert.Equal((byte)sent, Assert.Single(output));
    }

    private static void SetCb2(Vic20Bus bus, bool high) => bus.Write(0x911C, high ? (byte)0xE0 : (byte)0xC0);

    private static BuiltMachine CreateMachine()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, Vic20RomSet.KernalSize).ToArray();
        new byte[] { 0x31, 0x33, 0x35, 0x37, 0x39, 0x2B, 0x5C, 0x14 }.CopyTo(kernal, 0x100);
        for (var index = 0; index < 64; index++)
        {
            kernal[0x108 + index] = (byte)index;
            kernal[0x149 + index] = (byte)index;
        }
        kernal[0x148] = 0xFF;
        kernal[0x1FFC] = 0x00;
        kernal[0x1FFD] = 0xE0;
        var roms = new Vic20RomSet(new byte[Vic20RomSet.BasicSize], kernal,
            new byte[Vic20RomSet.ChargenSize]);
        return Vic20Machine.Create(roms);
    }
}
