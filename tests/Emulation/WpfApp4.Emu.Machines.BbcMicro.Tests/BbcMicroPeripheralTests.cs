using WpfApp4.Emu.Machines.BbcMicro;
using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcMicroPeripheralTests
{
    [Fact]
    public void CpuReceivesDfsSectorThroughFdcNmi()
    {
        byte[] rom = new byte[16384];
        byte[] nmi = [0x48, 0xAD, 0x84, 0xFE, 0x29, 0x02, 0xF0, 0x0E,
            0xAD, 0x87, 0xFE, 0x9D, 0x00, 0x20, 0xE8, 0xD0, 0x05,
            0xA9, 0xA5, 0x8D, 0x00, 0x21, 0x68, 0x40];
        nmi.CopyTo(rom, 0);
        rom[0x3FFA] = 0x00; rom[0x3FFB] = 0xC0;
        var machine = BbcMicroMachine.Create(osRom: rom);
        byte[] program = [0xA9, 0x02, 0x8D, 0x80, 0xFE, 0xA9, 0x01, 0x8D, 0x86, 0xFE,
            0xA9, 0x80, 0x8D, 0x84, 0xFE, 0x4C, 0x0F, 0x10];
        for (int i = 0; i < program.Length; i++) machine.Bus.Write((ushort)(0x1000 + i), program[i]);
        byte[] sector = Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xA5)).ToArray();
        machine.InsertDisk(1, new TestDisk(sector));
        machine.Cpu.SetRegister("PC", 0x1000);
        for (int i = 0; i < 10 && machine.Bus.Read((ushort)0x2100) != 0xA5; i++) machine.StepFrame();
        Assert.Equal(0xA5, machine.Bus.Read((ushort)0x2100));
        Assert.Equal(sector, Enumerable.Range(0x2000, 256).Select(a => machine.Bus.Read((ushort)a)));
        Assert.Equal(1, machine.Bus.Fdc.SelectedDrive);
    }

    private sealed class TestDisk(byte[] sector) : IDiskImage
    {
        public int Tracks => 40;
        public int Sides => 1;
        public int SectorsPerTrack => 10;
        public int SectorSize => 256;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int number) => sector;
        public void WriteSector(int track, int side, int number, ReadOnlySpan<byte> data) => throw new NotSupportedException();
    }

    [Fact]
    public void TextInputAcceptsOsCommandsAndRejectsUnsupportedCharacters()
    {
        BbcMicroBus bus = new();
        Assert.False(bus.TypeText("LOAD €"));
        Assert.True(bus.TypeText("*LOAD \"TEST\" 1900\r"));
        Assert.True(bus.TypeText("!\"#$%&'()*=+<>?:@^"));
    }

    [Fact]
    public void PrinterUserViaStrobeCapturesDataAndSignalsAck()
    {
        BbcMicroBus bus = new();
        List<byte> sent = [];
        bus.PrinterByte += sent.Add;
        bus.PrinterReady = () => true;
        bus.Write((ushort)0xfe63, 0xff);
        bus.Write((ushort)0xfe6f, 0x41);
        bus.Write((ushort)0xfe6e, 0x82);
        bus.Write((ushort)0xfe6c, 0x0c);
        Assert.Empty(sent);
        bus.Write((ushort)0xfe6c, 0x0e);
        Assert.Equal(0x41, Assert.Single(sent));
        Assert.True(bus.UserVia.Irq);
    }

    [Fact]
    public void SerialModeRoutesBytesThroughAcia()
    {
        BbcMicroBus bus = new();
        List<byte> sent = [];
        bus.SerialTransmitted += sent.Add;
        Assert.False(bus.ReceiveSerial(0x41));
        bus.Write((ushort)0xfe10, 0x40);
        bus.Write((ushort)0xfe08, 0x80);
        Assert.True(bus.ReceiveSerial(0x41));
        Assert.Equal(0x81, bus.Read((ushort)0xfe08) & 0x81);
        Assert.Equal(0x41, bus.Read((ushort)0xfe09));
        bus.Write((ushort)0xfe09, 0x42);
        Assert.Equal(0x42, Assert.Single(sent));
    }

    [Fact]
    public void TapeAdvancesOnlyWithMotorAndCassetteSelected()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0, 1, 1, 0, 0, 0, 0x41];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(0, tape.Position);
        bus.Write((ushort)0xfe10, 0x80);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(1, tape.Position);
        Assert.Equal(0x41, bus.Read((ushort)0xfe09));
    }

    [Fact]
    public void TapeRejectsTruncatedChunk()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0, 1, 8, 0, 0, 0, 0x41];
        Assert.Throws<InvalidDataException>(() => BbcUefTape.Parse(image));
    }

    [Fact]
    public void CassetteCarrierSignalsAciaUntilDataRegisterIsRead()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0x10, 0x01, 2, 0, 0, 0, 10, 0];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Write((ushort)0xfe08, 0x80);
        bus.Write((ushort)0xfe10, 0x80);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(0x84, bus.Read((ushort)0xfe08) & 0x84);
        _ = bus.Read((ushort)0xfe09);
        Assert.Equal(0, bus.Read((ushort)0xfe08) & 0x84);
    }
}
