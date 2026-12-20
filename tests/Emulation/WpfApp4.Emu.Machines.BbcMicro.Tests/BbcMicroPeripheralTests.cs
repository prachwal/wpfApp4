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
    public void CassetteCarrierIsVisibleDuringTheTone()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0x10, 0x01, 2, 0, 0, 0, 10, 0];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Write((ushort)0xfe08, 0x80);
        bus.Write((ushort)0xfe10, 0x80);
        Assert.Equal(0x04, bus.Read((ushort)0xfe08) & 0x04);
        _ = bus.Read((ushort)0xfe09);
        Assert.Equal(0x04, bus.Read((ushort)0xfe08) & 0x04);
        bus.Advance(BbcMicroBus.ClockHz);
        Assert.Equal(0x84, bus.Read((ushort)0xfe08) & 0x84);
        Assert.Equal(0xff, bus.Read((ushort)0xfe09));
        Assert.Equal(0, bus.Read((ushort)0xfe08) & 0x84);
    }

    [Fact]
    public void CassetteCarrierChangesWhenTheFollowingByteArrives()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0,
            0x10, 0x01, 2, 0, 0, 0, 10, 0,
            0x00, 0x01, 1, 0, 0, 0, 0x2a,
            0x10, 0x01, 2, 0, 0, 0, 10, 0];
        BbcUefTape tape = BbcUefTape.Parse(image);
        tape.Playing = true;
        BbcMicroBus bus = new();
        bus.SetTape(tape);
        bus.Write((ushort)0xfe10, 0x80);
        const int byteCycles = BbcMicroBus.ClockHz / 1200 * 10;
        bus.Advance(byteCycles + 1);
        Assert.Equal(0x04, bus.Read((ushort)0xfe08) & 0x04);
        Assert.Equal(0xff, bus.Read((ushort)0xfe09));
        bus.Advance(byteCycles - 1);
        Assert.Equal(0x01, bus.Read((ushort)0xfe08) & 0x05);
        Assert.Equal(0x2a, bus.Read((ushort)0xfe09));
        Assert.Equal(0x04, bus.Read((ushort)0xfe08) & 0x04);
    }

    [Fact]
    public void OsLoadsAndRunsNamedCassetteProgramWhenRomsAreAvailable()
    {
        string roms = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "bbcmicro"));
        string os = Path.Combine(roms, "os.rom");
        string basic = Path.Combine(roms, "basic.rom");
        if (!File.Exists(os) || !File.Exists(basic)) return;

        var machine = BbcMicroMachine.Create(File.ReadAllBytes(os), File.ReadAllBytes(basic));
        for (int i = 0; i < 120; i++) machine.StepFrame();
        Assert.True(machine.TypeText("*TAPE\r"));
        for (int i = 0; i < 60; i++) machine.StepFrame();
        Assert.True(machine.TypeText("*LOAD TEST 1900\r"));
        for (int i = 0; i < 200; i++) machine.StepFrame();

        // BBC header and data CRCs are stored most significant byte first.
        byte[] image = [.. "UEF File!\0"u8, 0, 0,
            0x10, 0x01, 2, 0, 0, 0, 0x70, 0x17,
            0x00, 0x01, 0x21, 0, 0, 0,
            0x2a, 0x54, 0x45, 0x53, 0x54, 0, 0, 0x19, 0xff, 0xff, 0, 0x19, 0xff, 0xff,
            0, 0, 6, 0, 0x80, 0, 0, 0, 0, 0xfb, 0xa4, 0xa9, 0x42, 0x8d, 0x08, 0x19, 0x60, 0x64, 0x73,
            0x10, 0x01, 2, 0, 0, 0, 0xb8, 0x0b];
        var tape = BbcUefTape.Parse(image);
        machine.Bus.SetTape(tape);
        tape.Playing = true;
        for (int i = 0; i < 400; i++) machine.StepFrame();
        Assert.Equal(0xa9, machine.Bus.Read((ushort)0x1900));
        Assert.True(machine.TypeText("CALL &1900\r"));
        for (int i = 0; i < 150; i++) machine.StepFrame();
        Assert.Equal(0x42, machine.Bus.Read((ushort)0x1908));
    }
}
