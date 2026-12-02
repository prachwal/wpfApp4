using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Modules.Atari800.Tests;

public sealed class AtariSioPrinterTests
{
    [Fact]
    public void SioWrite_CapturesRecordAndTakesPriorityOverFujiNet()
    {
        using var fujiNet = new FujiNetSio(0);
        var capture = new PrintCapture();
        var drive = new AtariSioDiskDrive(1_773_447) { FujiNet = fujiNet, Printer = new AtariSioPrinter(capture) };
        var bus = new FlatBus();
        var cpu = new Cpu6502(bus);
        SetDcb(bus, 0x40, 0x57, 3);
        bus.Write(0x0400, (byte)'H'); bus.Write(0x0401, (byte)'I'); bus.Write(0x0402, 0x9B);

        var trap = drive.HandleSio(cpu, bus);

        Assert.Equal(27, trap.Cycles);
        Assert.Equal(new byte[] { (byte)'H', (byte)'I', 0x9B }, capture.ToArray());
        Assert.Equal(1, bus.Read(0x0303));
        Assert.Equal(1, cpu.GetRegister("Y"));
        Assert.Equal(0, cpu.GetRegister("P") & 1);
    }

    [Fact]
    public void StatusCommand_ReturnsFourBytePrinterStatus()
    {
        var capture = new PrintCapture();
        var printer = new AtariSioPrinter(capture);
        var bus = new FlatBus();
        bus.Write(0x0400, 0xFF); bus.Write(0x0401, 0xFF); bus.Write(0x0402, 0xFF); bus.Write(0x0403, 0xFF);

        int status = printer.Execute(0x53, 0x0400, 4, 0, 0, bus);

        Assert.Equal(1, status);
        Assert.Equal(new byte[] { 0, 0x4E, 6, 0 }, Enumerable.Range(0, 4).Select(index => bus.Read((uint)(0x0400 + index))).ToArray());
        Assert.Equal(144, printer.Execute(0x99, 0x0400, 4, 0, 0, bus));
    }

    [Fact]
    public void MultipleWrites_AccumulateAsOnePrintJob()
    {
        var capture = new PrintCapture();
        var printer = new AtariSioPrinter(capture);
        var bus = new FlatBus();
        byte[] first = [(byte)'A', (byte)'T'];
        byte[] second = [(byte)'A', (byte)'R', (byte)'I', 0x9B];
        for (int index = 0; index < first.Length; index++) bus.Write((uint)(0x400 + index), first[index]);
        for (int index = 0; index < second.Length; index++) bus.Write((uint)(0x410 + index), second[index]);

        Assert.Equal(1, printer.Execute(0x57, 0x0400, first.Length, 0, 0, bus));
        Assert.Equal(1, printer.Execute(0x57, 0x0410, second.Length, 0, 0, bus));
        Assert.Equal("ATARI\r\n", System.Text.Encoding.ASCII.GetString(new AtasciiFilter().Process(capture.ToArray())));
    }

    private static void SetDcb(FlatBus bus, byte device, byte command, int length)
    {
        bus.Write(0x0300, device); bus.Write(0x0301, 1); bus.Write(0x0302, command); bus.Write(0x0303, 0x80);
        bus.Write(0x0304, 0); bus.Write(0x0305, 4); bus.Write(0x0308, (byte)length); bus.Write(0x0309, (byte)(length >> 8));
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[65536];
        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
    }
}
