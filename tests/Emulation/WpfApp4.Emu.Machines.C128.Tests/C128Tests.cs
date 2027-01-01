using WpfApp4.Emu.Machines.C128;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VdcVerticalSmoothScrollAdvancesSourceScanlines(bool bitmap)
    {
        C128Vdc vdc = new();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        void Store(int address, byte value)
        {
            Write(18, (byte)(address >> 8)); Write(19, (byte)address); Write(31, value);
        }
        Write(1, 1); Write(9, 1); Write(26, 0x10); Write(25, bitmap ? (byte)0xC0 : (byte)0);
        if (bitmap)
        {
            Write(20, 8);
            Store(0, 0x80); Store(1, 0x40); Store(0x0800, 3); Store(0x0801, 5);
        }
        else
        {
            Write(12, 4); Write(28, 0x20);
            Store(0x0400, 1); Store(0x0401, 2);
            Store(0x2011, 0x80); Store(0x2020, 0x40);
        }
        Write(24, 1);
        byte[] frame = new byte[C128Vdc.Width * C128Vdc.Height];
        vdc.Render(frame);
        Assert.Equal(bitmap ? 3 : 1, (int)frame[0]); Assert.Equal(0, (int)frame[1]);
        Assert.Equal(0, (int)frame[C128Vdc.Width]); Assert.Equal(bitmap ? 5 : 1, (int)frame[C128Vdc.Width + 1]);
    }

    [Theory]
    [InlineData(false, false, 1, 0)]
    [InlineData(false, true, 0, 1)]
    [InlineData(true, false, 3, 5)]
    [InlineData(true, true, 5, 3)]
    public void VdcBitmapAttributesAndScreenReverse(bool attributes, bool reverse, int first, int second)
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        void Store(int address, byte value)
        {
            Write(18, (byte)(address >> 8)); Write(19, (byte)address); Write(31, value);
        }
        Write(1, 80); Write(25, attributes ? (byte)0xC0 : (byte)0x80);
        Write(24, reverse ? (byte)0x40 : (byte)0); Write(26, 0x10); Write(20, 8);
        Store(0, 0x80); Store(0x0800, 0x53);
        byte[] frame = new byte[C128Vdc.Width * C128Vdc.Height];
        vdc.Render(frame);
        Assert.Equal(first, (int)frame[0]); Assert.Equal(second, (int)frame[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VdcRenderUsesProgrammedRowStride(bool bitmap)
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        void Store(int address, byte value)
        {
            Write(18, (byte)(address >> 8)); Write(19, (byte)address); Write(31, value);
        }
        Write(1, 80); Write(27, 4); Write(9, 0); Write(26, 0x10);
        Write(25, bitmap ? (byte)0x80 : (byte)0x40);
        if (bitmap) Store(84, 0x80);
        else
        {
            Write(12, 4); Write(20, 8); Write(28, 0x20);
            Store(0x0400 + 84, 1); Store(0x0800 + 84, 3); Store(0x2010, 0x80);
        }
        byte[] frame = new byte[C128Vdc.Width * C128Vdc.Height];
        vdc.Render(frame);
        Assert.Equal(bitmap ? 1 : 3, (int)frame[C128Vdc.Width]);
    }

    private static void WaitForVdc(C128Vdc vdc)
    {
        while ((vdc.ReadStatus() & 0x80) == 0) vdc.Advance(1);
    }

    [Fact]
    public void VdcReadsThePrefetchedByteAndRestoresTheLatch()
    {
        C128Vdc vdc = new();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(18, 0); Write(19, 0xFF); Write(31, 0xA5); Write(31, 0x5A);
        Write(18, 0); Write(19, 0xFF);
        C128VdcState state = vdc.Capture();
        state.Ram[0xFF] = 0x11;
        state.Ram[0x100] = 0x22;
        C128Vdc restored = new();
        restored.Restore(state);
        restored.Select(31);
        Assert.Equal(0xA5, restored.ReadData());
        Assert.Equal(0x22, restored.ReadData());
        Assert.Equal(0, restored.ReadData());
    }

    [Theory]
    [InlineData(0x4000, 0x00, 0x0100, 0x0100)]
    [InlineData(0x4000, 0x10, 0x0200, 0x0100)]
    [InlineData(0x10000, 0x00, 0x0100, 0x0300)]
    [InlineData(0x10000, 0x10, 0x4100, 0x4100)]
    public void VdcDramAddressingUsesTheSelectedMultiplexingMode(int size, byte mode, int address, int physical)
    {
        var vdc = new C128Vdc(size);
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(28, mode);
        Write(18, (byte)(address >> 8)); Write(19, (byte)address); Write(31, 0xA5);
        Assert.Equal(0xA5, vdc.Capture().Ram[physical]);
        Assert.Equal(0xA5, vdc.ReadVideoRam(address));
        Write(18, (byte)(address >> 8)); Write(19, (byte)address);
        vdc.Select(31); Assert.Equal(0xA5, vdc.ReadData());
    }

    [Theory]
    [InlineData(0x4000, 0x10, 0x0100, 0x0000)]
    [InlineData(0x10000, 0x00, 0x4000, 0x0000)]
    public void VdcMismatchedDramModesAliasAddresses(int size, byte mode, int first, int alias)
    {
        var vdc = new C128Vdc(size);
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(28, mode);
        Write(18, (byte)(first >> 8)); Write(19, (byte)first); Write(31, 0x6B);
        Assert.Equal(0x6B, vdc.ReadVideoRam(alias));
        Write(18, (byte)(alias >> 8)); Write(19, (byte)alias);
        vdc.Select(31); Assert.Equal(0x6B, vdc.ReadData());
    }

    [Fact]
    public void VdcDiscardsWritesWhileUpdateIsBusy()
    {
        var vdc = new C128Vdc();
        vdc.Select(19); vdc.WriteData(0);
        vdc.Select(24); vdc.WriteData(0x80);
        vdc.Select(31); vdc.WriteData(0x55);
        Assert.Equal(0, vdc.ReadVideoRam(0));
        WaitForVdc(vdc);
        vdc.Select(24); Assert.Equal(0, vdc.ReadData());
        vdc.Select(31); vdc.WriteData(0x55);
        Assert.Equal(0x55, vdc.ReadVideoRam(0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CpuVdcFillRequiresReadyPolling(bool poll)
    {
        // Independent 8502 loop based on the hardware comparison in
        // https://github.com/xahmol/VDCVICEtesting
        byte[] system = new byte[0x4000];
        byte[] boot = [0x3E, 1, 0x32, 0x05, 0xD5]; // Z80 selects 8502
        boot.CopyTo(system, 0x1000);
        system[0x3FFC] = 0; system[0x3FFD] = 0xE0;
        byte[] start = [0xA9, 0x66, 0xA2, 0x1F, 0x8E, 0x00, 0xD6, 0xA0, 0]; // LDA; LDX; STX; LDY #0
        start.CopyTo(system, 0x2000);
        int position = start.Length;
        if (poll)
        {
            byte[] wait = [0x2C, 0x00, 0xD6, 0x10, 0xFB]; // BIT $D600; BPL wait
            wait.CopyTo(system, 0x2000 + position); position += wait.Length;
        }
        byte[] end = [0x8D, 0x01, 0xD6, 0xC8, 0xD0, 0, 0xA9, 1, 0x8D, 0x00, 0x02, 0x4C, 0, 0xE0];
        end[5] = unchecked((byte)(start.Length - (position + 6))); // BNE loop
        end[12] = (byte)(position + 11); // JMP to itself
        end.CopyTo(system, 0x2000 + position);
        using var machine = new C128Machine(new(new byte[0x8000], system, new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        foreach (var (register, value) in new (byte, byte)[] { (0, 126), (4, 39), (9, 7), (6, 25) })
        {
            machine.Vdc.Select(register); machine.Vdc.WriteData(value);
        }
        for (int step = 0; step < 100_000 && machine.ReadRam(0x0200) == 0; step++) machine.Step();
        Assert.Equal(1, machine.ReadRam(0x0200));
        int written = Enumerable.Range(0, 256).Count(address => machine.Vdc.ReadVideoRam(address) == 0x66);
        if (poll) Assert.Equal(256, written);
        else Assert.InRange(written, 1, 255);
    }

    [Fact]
    public void MmuNotifiesOnlyWhenFastSerialDirectionChanges()
    {
        var bus = new C128Bus(Roms());
        List<bool> directions = [];
        bus.FastSerialDirectionChanged += () => directions.Add(bus.FastSerialOutput);
        bus.Out(0xD505, 8);
        bus.Out(0xD505, 8);
        bus.Out(0xD505, 0);
        bus.Out(0xD505, 0x48);
        Assert.Collection(directions, Assert.True, Assert.False);
        Assert.False(bus.FastSerialOutput);
    }

    [Fact]
    public void Physical1571RestoresDriveAndMountedMediaAndRejectsChangedFiles()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.d71");
        byte[] image = new byte[349_696];
        byte[] driveRom = new byte[0x8000];
        driveRom[0] = 0x4C; driveRom[1] = 0; driveRom[2] = 0x80;
        driveRom[0x7FFC] = 0; driveRom[0x7FFD] = 0x80;
        File.WriteAllBytes(path, image);
        try
        {
            using var machine = new C128Machine(Roms(), driveRom);
            var drive = Assert.IsType<C128PhysicalDrive>(machine.PhysicalDrive);
            drive.Insert(path, writable: false);
            for (int i = 0; i < 20; i++) machine.Step();
            var saved = machine.Capture();
            Assert.True(saved.PhysicalDrive!.Drive.TotalDriveCycles > 0);
            Assert.Equal(168, saved.PhysicalDrive.Drive.Mechanics.Tracks.Length);
            byte[] json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(saved);
            var decoded = System.Text.Json.JsonSerializer.Deserialize<C128MachineState>(json)!;
            for (int i = 0; i < 20; i++) machine.Step();
            machine.Restore(decoded);
            Assert.Equal(saved.PhysicalDrive.Drive.TotalDriveCycles, machine.Capture().PhysicalDrive!.Drive.TotalDriveCycles);
            image[0] = 1;
            File.WriteAllBytes(path, image);
            Assert.Throws<ArgumentException>(() => machine.Restore(saved));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Z80OddTStatesAccumulateAcrossInstructionsAndRestore()
    {
        byte[] system = new byte[0x4000];
        byte[] program = [0x06, 0x00, 0x06, 0x00]; // LD B,0: seven T-states each
        program.CopyTo(system, 0x1000);
        var machine = new C128Machine(new(new byte[0x8000], system, new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        Assert.Equal(3, machine.Step().Cycles);
        var saved = machine.Capture();
        Assert.Equal(4, machine.Step().Cycles);
        machine.Restore(saved);
        Assert.Equal(4, machine.Step().Cycles);
    }

    [Fact]
    public void VdcRegisterReadsSetUnusedBitsAndIgnoreLightPenWrites()
    {
        var vdc = new C128Vdc();
        vdc.Select(8);
        vdc.WriteData(1);
        Assert.Equal(0xFD, vdc.ReadData());
        vdc.Select(9);
        vdc.WriteData(7);
        Assert.Equal(0xE7, vdc.ReadData());
        vdc.Select(16);
        vdc.WriteData(0x55);
        Assert.Equal(0, vdc.ReadData());
        vdc.Select(37);
        Assert.Equal(0xFF, vdc.ReadData());
    }

    [Fact]
    public void VdcDisplayEnableChangesAtTheNextCharacterRow()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(0, 9); Write(22, 0x70); Write(4, 3); Write(9, 3); Write(6, 2);
        vdc.Advance(5);
        Assert.Equal(0, vdc.ReadStatus() & 0x20);
        Write(6, 0);
        Assert.Equal(0, vdc.ReadStatus() & 0x20);
        vdc.Advance(15);
        Assert.Equal(0x20, vdc.ReadStatus() & 0x20);
    }

    [Fact]
    public void VdcRasterKeepsItsPositionWhenCharacterHeightChanges()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(0, 9); Write(22, 0x70); Write(4, 3); Write(9, 1); Write(6, 2);
        vdc.Advance(20);
        Assert.Equal(0x20, vdc.ReadStatus() & 0x20);

        Write(9, 3);
        Assert.Equal(0x20, vdc.ReadStatus() & 0x20);
        var state = vdc.Capture();
        var restored = new C128Vdc();
        restored.Restore(state);
        vdc.Advance(40);
        for (int i = 0; i < 40; i++) { restored.Advance(1); _ = restored.ReadStatus(); }
        Assert.Equal(0, vdc.ReadStatus() & 0x20);
        Assert.Equal(vdc.ReadStatus(), restored.ReadStatus());
        Assert.Equal(vdc.Capture().Raster, restored.Capture().Raster);
        Assert.Throws<ArgumentException>(() => restored.Restore(state with
        {
            Raster = new C128VdcRasterState(0, 0, 0, 32, -1)
        }));
    }

    [Fact]
    public void VdcBlankingFollowsProgrammedRasterAndMemoryOperationsReportBusy()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(0, 9); Write(22, 0x70); Write(4, 3); Write(9, 1); Write(6, 2);
        Assert.Equal(0x80, vdc.ReadStatus() & 0xA0);
        vdc.Advance(20);
        Assert.Equal(0xA0, vdc.ReadStatus() & 0xA0);
        vdc.Advance(20);
        Assert.Equal(0x80, vdc.ReadStatus() & 0xA0);
        Write(31, 0x55);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
        Write(30, 4);
        var saved = vdc.Capture();
        vdc.Advance(2);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
        vdc.Advance(1);
        Assert.Equal(0x80, vdc.ReadStatus() & 0x80);
        vdc.Restore(saved);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
    }

    [Fact]
    public void VdcMemoryReadyDependsOnDisplayAndCopyLength()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(0, 99); Write(4, 9); Write(6, 8); Write(9, 7);
        Write(18, 0); Write(19, 0);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
        vdc.Advance(42);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
        vdc.Advance(1);
        Assert.Equal(0x80, vdc.ReadStatus() & 0x80);
        Write(24, 0x80); Write(32, 0); Write(33, 0); Write(30, 10);
        var state = vdc.Capture();
        vdc.Advance(11);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
        vdc.Advance(1);
        Assert.Equal(0x80, vdc.ReadStatus() & 0x80);
        vdc.Restore(state);
        Assert.Equal(0, vdc.ReadStatus() & 0x80);
    }

    [Fact]
    public void GenericC128CartridgeMapsBothBlocksAndMustMatchSavedState()
    {
        byte[] crt = new byte[64 + 2 * (16 + 0x2000)];
        "C128 CARTRIDGE  "u8.CopyTo(crt);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crt.AsSpan(16), 64);
        for (int chip = 0; chip < 2; chip++)
        {
            int offset = 64 + chip * (16 + 0x2000);
            "CHIP"u8.CopyTo(crt.AsSpan(offset));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crt.AsSpan(offset + 4), 16 + 0x2000);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(crt.AsSpan(offset + 12), (ushort)(chip == 0 ? 0x8000 : 0xC000));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(crt.AsSpan(offset + 14), 0x2000);
            crt[offset + 16] = (byte)(0x51 + chip);
        }
        var machine = new C128Machine(Roms());
        machine.Bus.Cartridge = C128Cartridge.Parse(crt);
        machine.Bus.Write8502(0xFF00, 0x2A);
        Assert.Equal(0x51, machine.Bus.Read8502(0x8000));
        Assert.Equal(0x51, machine.Bus.Read8502(0xA000));
        Assert.Equal(0x52, machine.Bus.Read8502(0xC000));
        Assert.Equal(0x52, machine.Bus.Read8502(0xE000));
        var saved = machine.Capture();
        machine.Bus.Cartridge = null;
        Assert.Throws<ArgumentException>(() => machine.Restore(saved));
        machine.Bus.Cartridge = C128Cartridge.Parse(crt);
        machine.Restore(saved);
        crt[0x16] = 1;
        Assert.Throws<InvalidDataException>(() => C128Cartridge.Parse(crt));
    }

    [Fact]
    public void VdcRendersAndBlinksHardwareCursorAtCursorAddress()
    {
        var vdc = new C128Vdc();
        void WriteReg(byte reg, byte val) { vdc.Select(reg); vdc.WriteData(val); }
        WriteReg(1, 80);    // 80 columns
        WriteReg(9, 7);     // 8 scanlines tall
        WriteReg(12, 0); WriteReg(13, 0); // screen at 0x0000
        WriteReg(14, 0); WriteReg(15, 2); // cursor at cell 2
        WriteReg(10, 0x40); // mode 2 (fast blink) start 0 -> actually 0x40 = mode 2
        WriteReg(11, 7);    // end scanline 7
        WriteReg(26, 0xF0); // white fg, black bg
        WriteReg(28, 0x20); // char base 0x2000

        var pixels = new byte[C128Vdc.Width * C128Vdc.Height];
        vdc.Render(pixels);
        Assert.Equal(15, pixels[2 * 8]); // cursor inverted on phase 0

        vdc.Advance(160_000);
        vdc.Render(pixels);
        Assert.Equal(0, pixels[2 * 8]); // cursor blinked off on phase 1

        // Disabled mode (0x20) stays off
        WriteReg(10, 0x20);
        vdc.Render(pixels);
        Assert.Equal(0, pixels[2 * 8]);

        // Solid mode (0x00) stays on
        WriteReg(10, 0x00);
        vdc.Render(pixels);
        Assert.Equal(15, pixels[2 * 8]);
    }

    [Fact]
    public void ExtendedKeyboardAndCapsLockUseC128LinesAndSurviveRestore()
    {
        var machine = new C128Machine(Roms());
        var bus = machine.Bus;
        bus.Write8502(0xDC02, 0xFF);
        bus.Write8502(0xDC00, 0xFF);
        bus.Write8502(0xD02F, 0xFE); // K0
        machine.SetExtendedKey(C128ExtendedKey.Help, true);
        machine.SetExtendedKey(C128ExtendedKey.Escape, true);
        bus.CapsLock = true;
        Assert.Equal(0, bus.Read8502(0xDC01) & 1);
        Assert.Equal(0, bus.Read8502(1) & 0x40);
        var saved = machine.Capture();
        bus.Write8502(0xD02F, 0xFD); // K1
        Assert.Equal(0, bus.Read8502(0xDC01) & 1);
        machine.SetExtendedKey(C128ExtendedKey.Escape, false);
        Assert.Equal(1, bus.Read8502(0xDC01) & 1);
        bus.CapsLock = false;
        machine.Restore(saved);
        Assert.Equal(0xFE, bus.Read8502(0xD02F) & 0xFE);
        Assert.Equal(0, bus.Read8502(0xDC01) & 1);
        Assert.Equal(0, bus.Read8502(1) & 0x40);
        bus.Write8502(0xFF00, 0);
        bus.Write8502(0xD505, 0x41);
        Assert.Equal(1, bus.Read8502(0xDC01) & 1); // C128 extra keys do not appear in C64 mode
    }

    [Fact]
    public void KeyboardQueueAndCassetteTransportSurviveSerializedState()
    {
        string path = Path.Combine(Path.GetTempPath(), $"c128-state-{Guid.NewGuid():N}.tap");
        var machine = new C128Machine(Roms());
        try
        {
            machine.Cassette.Insert(path, writable: true);
            machine.Cassette.Play();
            Assert.Equal(0, machine.Bus.Read8502(1) & 0x10);
            Assert.True(machine.Keyboard.TryEnqueueText("HELLO"u8));
            machine.Keyboard.Advance(256);
            machine.SetJoystick(1, WpfApp4.Emu.Abstractions.JoystickButtons.Fire);
            byte[] data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(machine.Capture());
            var saved = System.Text.Json.JsonSerializer.Deserialize<C128MachineState>(data)!;
            machine.Cassette.Stop();
            machine.Keyboard.Reset();
            machine.SetJoystick(1, WpfApp4.Emu.Abstractions.JoystickButtons.None);
            machine.Restore(saved);
            Assert.Equal(WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing, machine.Cassette.Mode);
            Assert.Equal(0, machine.Bus.Read8502(1) & 0x10);
            Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Fire, machine.GetJoystick(1));
            Assert.Equal(saved.Keyboard!.Pending.Length, machine.Keyboard.CaptureState().Pending.Length);
            File.AppendAllText(path, "changed");
            Assert.Throws<InvalidDataException>(() => machine.Restore(saved));
        }
        finally
        {
            machine.Cassette.Eject();
            File.Delete(path);
        }
    }

    private static C128Roms Roms()
    {
        var basic = new byte[0x8000];
        var system = new byte[0x4000];
        basic[0] = 0x42;
        system[0x1000] = 0x3E; system[0x1001] = 1; // LD A,1
        system[0x1002] = 0x32; system[0x1003] = 0x05; system[0x1004] = 0xD5; // LD ($D505),A
        system[0x2000] = 0xA9; system[0x2001] = 0; // LDA #0
        system[0x2002] = 0x8D; system[0x2003] = 0x05; system[0x2004] = 0xD5; // STA $D505
        system[0x3FFC] = 0; system[0x3FFD] = 0xE0;
        return new(basic, system, new byte[0x2000], new byte[0x2000], new byte[0x2000]);
    }

    [Fact]
    public void BankRomWriteThroughCommonRamAndPagePointers()
    {
        var bus = new C128Bus(Roms());
        Assert.Equal(0x42, bus.Read8502(0x4000));
        bus.Write8502(0x4000, 0x11);
        bus.Write8502(0xFF00, 0x7E);
        bus.Write8502(0x4000, 0x22);
        Assert.Equal(0x22, bus.Read8502(0x4000));
        bus.Write8502(0xFF00, 0x3E);
        Assert.Equal(0x11, bus.Read8502(0x4000));
        bus.Write8502(0xD506, 0x05);
        bus.Write8502(0xFF00, 0x7E);
        bus.Write8502(0x0200, 0x33);
        Assert.Equal(0x33, bus.ReadPhysical(0x0200));
        bus.Write8502(0xD508, 1);
        bus.Write8502(0xD507, 0x23);
        bus.Write8502(0x0002, 0x55);
        Assert.Equal(0x55, bus.ReadPhysical(0x12302));
    }

    [Fact]
    public void PresetsAndC64ModeFollowRegisterVisibility()
    {
        var bus = new C128Bus(Roms());
        bus.Write8502(0xD502, 0x7F);
        bus.Write8502(0xFF02, 0);
        Assert.Equal(0x7F, bus.Read8502(0xFF00));
        bus.Write8502(0xFF00, 0);
        bus.Write8502(0xD505, 0x41);
        Assert.True(bus.C64Mode);
        bus.Write8502(0xD505, 0);
        Assert.True(bus.C64Mode);
        bus.Reset();
        Assert.False(bus.C64Mode);
        Assert.True(bus.Z80Selected);
    }

    [Fact]
    public void DisplayKeySenseIsReadOnly()
    {
        var bus = new C128Bus(Roms()) { ColumnKey80 = true };
        bus.Write8502(0xD505, 0xB1);
        Assert.Equal(0, bus.Read8502(0xD505) & 0x80);
        bus.ColumnKey80 = false;
        Assert.Equal(0x80, bus.Read8502(0xD505) & 0x80);
    }

    [Fact]
    public void ProcessorsHandOffAtInstructionBoundariesAndRestore()
    {
        var machine = new C128Machine(Roms());
        Assert.True(machine.Z80Active);
        machine.Step(); machine.Step();
        Assert.False(machine.Z80Active);
        var state = machine.Capture();
        machine.Step(); machine.Step();
        Assert.True(machine.Z80Active);
        machine.Restore(state);
        Assert.False(machine.Z80Active);
        machine.Step(); machine.Step();
        Assert.True(machine.Z80Active);
    }

    [Fact]
    public void Z80BiosAndBankOneRamAllow8502Startup()
    {
        byte[] system = new byte[0x4000];
        byte[] boot = [0x3E, 0x3E, 0x32, 0x00, 0xFF, 0x3E, 0x00, 0x32, 0xFC, 0xFF,
            0x3E, 0x11, 0x32, 0xFD, 0xFF, 0x3E, 0x01, 0x32, 0x05, 0xD5];
        boot.CopyTo(system, 0x1000);
        var machine = new C128Machine(new(new byte[0x8000], system, new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        machine.Bus.LoadRam(0xD005, boot.AsSpan(5));
        machine.Bus.WritePhysical(0xD000, 0x5A);
        Assert.Equal(0x3E, machine.Bus.ReadZ80(0));
        machine.Bus.WriteZ80(0xFF00, 0x7E);
        machine.Bus.WriteZ80(0x0000, 0xA5);
        Assert.Equal(0xA5, machine.Bus.ReadZ80(0));
        Assert.Equal(0xA5, machine.Bus.ReadPhysical(0x10000));
        machine.Bus.WriteZ80(0xFF00, 0x3E);
        Assert.Equal(0x3E, machine.Bus.ReadZ80(0));
        Assert.Equal(0x5A, machine.Bus.ReadPhysical(0xD000));
        machine.Bus.WriteZ80(0xFF00, 0);
        machine.Bus.LoadRam(0x1100, [0xA9, 0x42, 0x8D, 0x00, 0x02]);
        var beforeStartup = machine.Capture();
        for (int step = 0; step < 20 && machine.Z80Active; step++) machine.Step();
        Assert.False(machine.Z80Active);
        Assert.Equal(0x1100, machine.ActiveCpu.GetRegister("PC"));
        for (int step = 0; step < 3; step++) machine.Step();
        Assert.Equal(0x42, machine.Bus.ReadPhysical(0x0200));
        machine.Restore(beforeStartup);
        for (int step = 0; step < 20 && machine.Z80Active; step++) machine.Step();
        Assert.False(machine.Z80Active);
        Assert.Equal(0x1100, machine.ActiveCpu.GetRegister("PC"));
    }

    [Fact]
    public void Z80ColorWindowDoesNotOverwriteRamWhenIoIsEnabled()
    {
        var bus = new C128Bus(Roms());
        ushort writtenAddress = 0;
        byte writtenValue = 0;
        bus.ReadIo = address => address == 0xD812 ? (byte)0xF5 : (byte)0xFF;
        bus.WriteIo = (address, value) => (writtenAddress, writtenValue) = (address, value);
        bus.WritePhysical(0x1012, 0x42);
        bus.WriteZ80(0xFF00, 0x3E);
        Assert.Equal(0xF5, bus.ReadZ80(0x1012));
        bus.WriteZ80(0x1012, 0xA7);
        Assert.Equal(0xD812, writtenAddress);
        Assert.Equal(0xA7, writtenValue);
        Assert.Equal(0x42, bus.ReadPhysical(0x1012));
        bus.WriteZ80(0xFF00, 0x3F);
        Assert.Equal(0x42, bus.ReadZ80(0x1012));
        bus.WriteZ80(0xFF00, 0x7E);
        bus.WriteZ80(0x1012, 0x66);
        Assert.Equal(0x66, bus.ReadPhysical(0x11012));
    }

    [Fact]
    public void ScreenTextReadsNativeAndCpmCharactersOnBothDisplays()
    {
        var machine = new C128Machine(Roms());
        byte[] characters = [1, 2, 0x20, 0x44, 0x49, 0x52, 0xC1];
        machine.Bus.Write8502(0xD018, 0x14);
        machine.Bus.LoadRam(0x0400, characters);
        Assert.StartsWith("AB DIRA", machine.ReadScreenText(), StringComparison.Ordinal);

        machine.Display80 = true;
        machine.Vdc.Select(18); machine.Vdc.WriteData(0);
        WaitForVdc(machine.Vdc);
        machine.Vdc.Select(19); machine.Vdc.WriteData(0);
        machine.Vdc.Select(31);
        foreach (byte value in characters) { WaitForVdc(machine.Vdc); machine.Vdc.WriteData(value); }
        Assert.StartsWith("AB DIRA", machine.ReadScreenText(), StringComparison.Ordinal);
    }

    [Fact]
    public void VdcDataPortAndBlockOperationsWrapAtVideoRamBoundary()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { WaitForVdc(vdc); vdc.Select(register); vdc.WriteData(value); }
        Write(18, 0x3F); Write(19, 0xFF); Write(31, 0x5A);
        Write(24, 0); Write(30, 2);
        Write(18, 0); Write(19, 0); vdc.Select(31);
        Assert.Equal(0x5A, vdc.ReadData());
        Assert.Equal(0x5A, vdc.ReadData());
        Assert.Equal(0, vdc.ReadData());
        Write(18, 0); Write(19, 8); Write(32, 0); Write(33, 0); Write(24, 0x80); Write(30, 3);
        Write(18, 0); Write(19, 8); vdc.Select(31);
        Assert.Equal(0x5A, vdc.ReadData());
    }
}
