using System.IO;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.C128;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128PeripheralsTests
{
    [Fact]
    public void UserPortSerialLoopbackFollowsPa2AndPreservesIecBitsOnReset()
    {
        using C128Machine machine = new(CreateTestRoms());
        machine.SerialPort.WirePlug = true;

        // Enable I/O bank in MMU ($FF00 = 0), switch to 8502 mode ($D505 bit 0 = 1) is unnecessary for Bus.Write8502 I/O:
        machine.Bus.Write8502(0xFF00, 0x00);
        // Set CIA-2 PA2 (TXD) as output and drive it low; leave IEC PA3..PA5 = 0 (released, active-low).
        machine.Bus.Write8502(0xDD02, 0x3F);
        machine.Bus.Write8502(0xDD00, 0x03); // PA2 = 0, PA3..PA5 = 0 (IEC released)

        for (int i = 0; i < 4; i++) _ = machine.Step();

        Assert.False(machine.UserPort.Pa2PinHigh);
        Assert.False(machine.UserPort.Flag2PinHigh);
        Assert.Equal(0, machine.Bus.Read8502(0xDD01) & 0x01); // RXD on PB0
        // IEC Clock (bit 6) and Data (bit 7) remain high while UserPort is active.
        Assert.Equal(0xC0, machine.Bus.Read8502(0xDD00) & 0xC0);

        // Drive PA2 high and verify RXD / FLAG2 return high.
        machine.Bus.Write8502(0xDD00, 0x07);
        for (int i = 0; i < 4; i++) _ = machine.Step();

        Assert.True(machine.UserPort.Pa2PinHigh);
        Assert.True(machine.UserPort.Flag2PinHigh);
        Assert.Equal(0x01, machine.Bus.Read8502(0xDD01) & 0x01);

        machine.Reset();
        Assert.True(machine.UserPort.Flag2PinHigh);
        Assert.Equal(0xFF, machine.UserPort.PortBPins);
    }

    [Fact]
    public void AttachPrinterAttachesReplacesAndDetachesIecDevice()
    {
        using C128Machine machine = new(CreateTestRoms());
        FakeIecPrinter printer1 = new(4);
        FakeIecPrinter printer2 = new(4);

        machine.AttachPrinter(printer1);
        SendIecListenByte(machine.Iec, 4, 0x41);
        Assert.Equal([0x41], printer1.Written);

        machine.AttachPrinter(printer2);
        SendIecListenByte(machine.Iec, 4, 0x42);
        Assert.Equal([0x41], printer1.Written);
        Assert.Equal([0x42], printer2.Written);

        machine.AttachPrinter(null);
        SendIecListenByte(machine.Iec, 4, 0x43);
        Assert.Equal([0x42], printer2.Written);
    }

    [Fact]
    public void FourDriveSlotsSupportMixedTypesAndValidateArguments()
    {
        string d64Path1 = Path.Combine(Path.GetTempPath(), $"c128-d9-{Guid.NewGuid():N}.d64");
        string d64Path2 = Path.Combine(Path.GetTempPath(), $"c128-d11-{Guid.NewGuid():N}.d64");
        File.WriteAllBytes(d64Path1, new byte[174_848]);
        File.WriteAllBytes(d64Path2, new byte[174_848]);

        try
        {
            byte[] rom1571 = Create1571Rom();
            byte[] rom1541 = Create1541Rom();

            using C128Machine machine = new(CreateTestRoms());
            Assert.Equal(4, machine.Drives.Count);
            Assert.Equal([8, 9, 10, 11], [.. machine.Drives.Select(d => d.DeviceNumber)]);
            Assert.Equal(C128DriveType.Hle1541, machine.Drives[0].DriveType);
            Assert.Equal(C128DriveType.None, machine.Drives[1].DriveType);
            Assert.Null(machine.PhysicalDrive);

            // Configure mixed drives: #8 HLE, #9 HLE, #10 Physical 1571, #11 Physical 1541.
            machine.ConfigureDrive(1, C128DriveType.Hle1541);
            machine.Drives[1].Insert(d64Path1, writable: false);
            machine.ConfigureDrive(2, C128DriveType.Physical1571, rom1571);
            machine.ConfigureDrive(3, C128DriveType.Physical1541, rom1541);
            machine.Drives[3].Insert(d64Path2, writable: false);

            Assert.True(machine.Drives[1].HasDisk);
            Assert.Equal(d64Path1, machine.Drives[1].Path);
            Assert.Equal(C128DriveType.Physical1571, machine.Drives[2].DriveType);
            Assert.Equal(C128DriveType.Physical1541, machine.Drives[3].DriveType);
            Assert.True(machine.Drives[3].HasDisk);
            Assert.True(machine.Iec.IsLineLevelMode);

            for (int i = 0; i < 10; i++) _ = machine.Step();
            Assert.True(machine.Drives[2].Physical1571!.Capture().Drive.TotalDriveCycles > 0);
            Assert.True(machine.Drives[3].Physical1541!.TotalDriveCycles > 0);

            machine.Drives[3].Eject();
            Assert.False(machine.Drives[3].HasDisk);

            // Removing all physical drives restores virtual IEC mode so #9 HLE answers IEC.
            machine.ConfigureDrive(2, C128DriveType.None);
            machine.ConfigureDrive(3, C128DriveType.None);
            Assert.False(machine.Iec.IsLineLevelMode);

            Assert.Equal(9, machine.Drives[1].HleDrive!.PrimaryAddress);
            SendIecListenByte(machine.Iec, 9, (byte)'#', secondary: 0xF2);
            Assert.NotEmpty(machine.Drives[1].HleDrive!.CaptureState().Channels);

            machine.Reset();

            // Validation checks.
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.ConfigureDrive(-1, C128DriveType.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.ConfigureDrive(4, C128DriveType.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.ConfigureDrive(1, (C128DriveType)99));
            Assert.Throws<ArgumentException>(() => machine.ConfigureDrive(2, C128DriveType.Physical1571, new byte[16]));
            Assert.Throws<ArgumentException>(() => machine.ConfigureDrive(3, C128DriveType.Physical1541, new byte[16]));
            Assert.Throws<InvalidOperationException>(() => machine.Drives[2].Insert(d64Path1, false));
        }
        finally
        {
            File.Delete(d64Path1);
            File.Delete(d64Path2);
        }
    }

    private static C128Roms CreateTestRoms()
    {
        byte[] system = new byte[0x4000];
        // Z80 JP $0000 at $1000 so stepping executes predictably.
        system[0x1000] = 0xC3;
        system[0x1001] = 0x00;
        system[0x1002] = 0x00;
        return new C128Roms(new byte[0x8000], system, new byte[0x2000], new byte[0x2000], new byte[0x2000]);
    }

    private static byte[] Create1571Rom()
    {
        byte[] rom = new byte[Cbm1571DriveMachine.RomSize];
        rom[0] = 0x4C; rom[1] = 0x00; rom[2] = 0x80;
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;
        return rom;
    }

    private static byte[] Create1541Rom()
    {
        byte[] rom = new byte[Cbm1541DriveMachine.RomSize];
        rom[0] = 0x4C; rom[1] = 0x00; rom[2] = 0xC0;
        rom[0x3FFC] = 0x00; rom[0x3FFD] = 0xC0;
        return rom;
    }

    private static void SendIecListenByte(CbmIecBus bus, int device, byte payload, byte secondary = 0xF0)
    {
        bus.SetHostClock(true);
        bus.SetHostData(true);

        // ATN low -> LISTEN device -> OPEN secondary -> ATN high -> data byte -> ATN low -> UNLISTEN -> ATN high.
        bus.SetHostAtn(false);
        WriteIecByte(bus, (byte)(0x20 + device));
        WriteIecByte(bus, secondary);
        bus.SetHostAtn(true);
        WriteIecByte(bus, payload);
        bus.SetHostAtn(false);
        WriteIecByte(bus, 0x3F);
        bus.SetHostAtn(true);
    }

    private static void WriteIecByte(CbmIecBus bus, byte value)
    {
        bus.SetHostClock(false);
        bus.SetHostClock(true);
        for (int bit = 0; bit < 8; bit++)
        {
            bus.SetHostClock(false);
            bus.SetHostData((value & (1 << bit)) != 0);
            bus.SetHostClock(true);
        }
        bus.SetHostClock(false);
        bus.SetHostData(true);
    }

    private sealed class FakeIecPrinter(int primaryAddress) : ICbmIecDevice
    {
        public int PrimaryAddress { get; } = primaryAddress;
        public bool DataAvailable => false;
        public List<byte> Written { get; } = [];
        public void OpenForHostWrite(byte secondaryAddress, bool openCommand) { }
        public void OpenForHostRead(byte secondaryAddress, bool openCommand) { }
        public void CloseChannel() { }
        public void CloseSecondary(byte secondaryAddress) { }
        public void Write(byte value) => Written.Add(value);
        public bool TryRead(out byte value) { value = 0; return false; }
    }
}
