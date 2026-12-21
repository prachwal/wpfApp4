using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoRs232AndTapeTests
{
    [Fact]
    public void Dragon32KeepsPrinterLinesSeparateFromCoCoSerialHardware()
    {
        CoCoBus coco = new();
        CoCoBus dragon = new(CoCoBus.Dragon32Profile);
        Assert.NotNull(coco.Serial);
        Assert.Null(dragon.Serial);
        Assert.Throws<ArgumentException>(() => dragon.AttachRs232Pak(new byte[4096]));
    }

    [Fact]
    public void DragonMaplinRunsCpuEchoAndRestoresMidFrame()
    {
        byte[] system = new byte[CoCoBus.SystemRomSize];
        byte[] code = [0x86, 0x15, 0xb7, 0xc0, 0x00, // 300 baud, 8N1
            0xb6, 0xc0, 0x00, 0x85, 0x01, 0x27, 0xf9,
            0xb6, 0xc0, 0x01, 0xb7, 0x00, 0x60, 0xb7, 0xc0, 0x01, 0x20, 0xfe];
        code.CopyTo(system, 0);
        system[0x3ffe] = 0x80;
        var machine = CoCoMachine.Create(CoCoBus.Dragon32Profile, systemRom: system);
        machine.Bus.AttachMaplinSerial();
        var serial = machine.Bus.MaplinSerial!;
        List<byte> sent = [];
        serial.FarReceived += value => sent.Add(value.Value);
        machine.Machine.Run(100, CancellationToken.None);
        Assert.True(serial.TrySendToComputer(0x5a));
        machine.Machine.Run(10000, CancellationToken.None);
        var state = machine.Capture();
        machine.Machine.Run(100000, CancellationToken.None);
        Assert.Equal(0x5a, machine.Bus.Read(0x0060));
        Assert.Equal(0x5a, Assert.Single(sent));
        sent.Clear();
        machine.Restore(state);
        machine.Machine.Run(100000, CancellationToken.None);
        Assert.Equal(0x5a, Assert.Single(sent));
        Assert.Throws<InvalidOperationException>(() => machine.Bus.AttachDiskController(new byte[8192]));
        Assert.Throws<InvalidOperationException>(() => machine.Bus.LoadCartridge(new byte[1]));
    }

    [Fact]
    public void MaplinReportsParityAndOverrunAndRestoresFlags()
    {
        DragonMaplinSerial serial = new();
        serial.Write(0, 0x09); // 7E1, clock /16
        serial.FarSettings = new(300, 7, SerialParity.Odd, 1);
        Assert.True(serial.TrySendToComputer(0x41));
        Assert.True(serial.TrySendToComputer(0x42));
        serial.Advance(100000);
        Assert.Equal(0x41, serial.Peek(1));
        Assert.Equal(0x41, serial.Read(1));
        Assert.Equal(0x21, serial.Read(0) & 0x61); // overrun becomes visible after the first read
        var state = serial.CaptureState();
        serial.Read(1);
        Assert.Equal(0, serial.Read(0) & 0x61);
        serial.RestoreState(state);
        Assert.Equal(0x21, serial.Read(0) & 0x61);
        serial.Read(1);
        Assert.True(serial.TrySendToComputer(0x43));
        serial.Advance(50000);
        Assert.Equal(0x41, serial.Read(0) & 0x41); // parity error and receive full
        Assert.Equal(0x43, serial.Read(1));
        Assert.Equal(0, serial.Read(0) & 0x71);
    }

    [Fact]
    public void MaplinReportsFramingErrorUntilDataIsRead()
    {
        DragonMaplinSerial serial = new();
        serial.Write(0, 0x15); // 8N1, clock /16
        serial.FarSettings = new(150);
        Assert.True(serial.TrySendToComputer(0));
        serial.Advance(100000);
        Assert.Equal(0x11, serial.Peek(0) & 0x11);
        serial.Read(1);
        Assert.Equal(0, serial.Read(0) & 0x11);
    }

    [Fact]
    public void Rs232ReceiveInterruptReachesCpuAndEchoesThroughAcia()
    {
        byte[] system = new byte[CoCoBus.SystemRomSize];
        // LDS #$7F00; enable FIRQ and PIA CB1 falling-edge interrupt; configure 6551 9600 8N1.
        byte[] main = [0x10, 0xce, 0x7f, 0x00, 0x1c, 0xbf,
            0x86, 0x05, 0xb7, 0xff, 0x23, 0x86, 0x1e, 0xb7, 0xff, 0x6b,
            0x86, 0x09, 0xb7, 0xff, 0x6a, 0x20, 0xfe];
        main.CopyTo(system, 0);
        // Acknowledge ACIA, store and echo the received byte, then acknowledge PIA and return.
        byte[] handler = [0xb6, 0xff, 0x69, 0xb6, 0xff, 0x68, 0xb7, 0x00, 0x60,
            0xb7, 0xff, 0x68, 0xb6, 0xff, 0x22, 0x3b];
        handler.CopyTo(system, 0x40);
        system[0x3ff6] = 0x80; system[0x3ff7] = 0x40;
        system[0x3ffe] = 0x80; system[0x3fff] = 0x00;
        var machine = CoCoMachine.Create(systemRom: system);
        machine.Bus.AttachRs232Pak(new byte[4096]);
        var acia = machine.Bus.Rs232Acia!;
        acia.FarSettings = new SerialLineSettings(9600);
        List<byte> sent = [];
        acia.FarReceived += value => sent.Add(value.Value);
        machine.Machine.Run(1000, CancellationToken.None);
        Assert.True(sent.Count == 0, $"Premature echo: {string.Join(',', sent)} PC={machine.Cpu.ProgramCounter:X4}");
        Assert.True(acia.TrySendToComputer(0x5a));
        machine.Machine.Run(10000, CancellationToken.None);
        Assert.Equal(0x5a, machine.Bus.Read(0x0060));
        Assert.Equal(0x5a, Assert.Single(sent));
    }

    [Fact]
    public void Rs232PakMapsRegistersAndRestoresState()
    {
        CoCoBus bus = new();
        byte[] rom = new byte[4096];
        rom[0] = 0x42;
        bus.AttachRs232Pak(rom);
        Assert.Equal(0x42, bus.Read(0xC000));
        Assert.Equal(0x42, bus.Read(0xD000));
        bus.Write(0xFF6B, 0x1E);
        bus.Write(0xFF6A, 0x09);
        CoCoBusSnapshot saved = bus.CaptureState();
        bus.Write(0xFF6B, 0);
        bus.RestoreState(saved);
        Assert.Equal(0x1E, bus.Peek(0xFF6B));
        Assert.Equal(0x09, bus.Peek(0xFF6A));
        Assert.Throws<InvalidOperationException>(() => bus.AttachDiskController(new byte[8192]));
        bus.DetachRs232Pak();
        Assert.Equal(0xFF, bus.Read(0xFF6B));
    }

    [Theory]
    [InlineData(CoCoBus.CoCoProfile)]
    [InlineData(CoCoBus.Dragon32Profile)]
    public void CassetteRecordsDacLevelsAndRestoresPosition(string profile)
    {
        CoCoBus bus = new(profile);
        bus.Write(0xff20, 0xff); // PIA A direction
        bus.Write(0xff21, 0x3c); // select data and turn on motor
        bus.TapeRecorder.Start();
        bus.Write(0xff20, 16 << 2);
        bus.Advance(1000);
        var state = bus.CaptureState();
        bus.Write(0xff20, 24 << 2);
        bus.Advance(1000);
        bus.Write(0xff21, 0x34);
        bus.Advance(1000);
        Assert.Equal(2000, bus.TapeRecorder.Capture().Cycles);
        byte[] wave = bus.TapeRecorder.ToWave(CoCoBus.ClockHz);
        Assert.NotEqual(BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44)),
            BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44 + 60 * 2)));
        bus.RestoreState(state);
        bus.Write(0xff20, 24 << 2);
        bus.Advance(1000);
        Assert.Equal(wave, bus.TapeRecorder.ToWave(CoCoBus.ClockHz));
        CoCoCassetteDeck deck = new();
        Assert.True(deck.LoadWave(wave));
    }

    [Theory]
    [InlineData(CoCoBus.CoCoProfile)]
    [InlineData(CoCoBus.Dragon32Profile)]
    public void TapeRecordsOnlyWhileMotorRuns(string profile)
    {
        CoCoBus bus = new(profile);
        bus.TapeRecorder.Start();
        bus.Advance(100);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0xFF21, 0x3C);
        Assert.True(bus.CassetteMotorOn);
        bus.Advance(100);
        Assert.True(bus.TapeRecorder.HasSignal);
        CoCoBusSnapshot state = bus.CaptureState();
        bus.TapeRecorder.Stop();
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
        Assert.True(bus.TapeRecorder.ToWave(CoCoBus.ClockHz).Length > 44);
    }
}
