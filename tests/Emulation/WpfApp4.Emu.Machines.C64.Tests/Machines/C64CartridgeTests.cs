using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64CartridgeTests
{
    private sealed class FakeCartridge(bool game, bool exrom) : IC64Cartridge
    {
        public string Name => "fake";
        public int HardwareType => 0;
        public int SizeKb => 16;
        public bool Game { get; set; } = game;
        public bool Exrom { get; set; } = exrom;
        public bool Nmi { get; private set; }
        public bool Irq { get; set; }
        public int FreezeCount { get; private set; }
        public (ushort Offset, byte Value)? LastRomlWrite { get; private set; }
        public (ushort Offset, byte Value)? LastRomhWrite { get; private set; }
        public int Io1Offset = -1, Io2Offset = -1;
        public byte ReadRoml(ushort offset) => 0x11;
        public byte ReadRomh(ushort offset) => 0x22;
        public void WriteRoml(ushort offset, byte value) => LastRomlWrite = (offset, value);
        public void WriteRomh(ushort offset, byte value) => LastRomhWrite = (offset, value);
        public byte ReadIo1(byte offset) { Io1Offset = offset; return 0x33; }
        public byte ReadIo2(byte offset) { Io2Offset = offset; return 0x44; }
        public void Reset() { }
        public void Freeze() { FreezeCount++; Nmi = true; }
        public void ReleaseNmi() => Nmi = false;
    }

    private static (C64Banking Bus, Machine Machine) NewBus(Action<C64Banking>? setup = null)
    {
        var roms = new C64RomSet(Enumerable.Repeat((byte)0xBA, C64RomSet.BasicSize).ToArray(),
            Enumerable.Repeat((byte)0xEE, C64RomSet.KernalSize).ToArray(), Enumerable.Repeat((byte)0xC4, C64RomSet.ChargenSize).ToArray());
        var built = C64Machine.Create(roms);
        var bus = Assert.IsType<C64Banking>(built.Machine.Bus);
        setup?.Invoke(bus);
        return (bus, built.Machine);
    }

    // game/exrom = linie aktywne (niskie); oczekiwane odczyty: $8000, $A000, $D000 (CHAR=$C4/IO=$00 z VIC), $E000
    [Theory]
    [InlineData(false, true, 0x07, 0x11, 0xBA, 0xEE)]  // 8K, LHC=111
    [InlineData(false, true, 0x06, 0x00, 0x00, 0xEE)]  // 8K, LHC=011: bez LORAM ROML znika
    [InlineData(true, true, 0x07, 0x11, 0x22, 0xEE)]   // 16K, LHC=111: ROMH zamiast BASIC
    [InlineData(true, true, 0x06, 0x00, 0x22, 0xEE)]   // 16K, LHC=011
    [InlineData(true, true, 0x04, 0x00, 0x00, 0x00)]   // 16K, LHC=001: sama RAM
    public void Pla_ShouldMapCartridgeRomIntoCpuSpace(bool game, bool exrom, byte pins, byte roml, byte romhOrBasic, byte kernal)
    {
        var (bus, _) = NewBus();
        bus.Write(0, 0x07);
        bus.Insert(new FakeCartridge(game, exrom));
        bus.Write(1, pins);
        Assert.Equal(roml, bus.Read(0x8000));
        Assert.Equal(romhOrBasic, bus.Read(0xA000));
        Assert.Equal(kernal, bus.Read(0xE000));
    }

    [Fact]
    public void Pla_WriteUnderRom_ShouldHitRam()
    {
        var (bus, _) = NewBus();
        bus.Write(0, 0x07);
        bus.Insert(new FakeCartridge(false, true));
        bus.Write(0x8000, 0x5A);
        Assert.Equal(0x11, bus.Read(0x8000));
        bus.Write(1, 0x00);
        Assert.Equal(0x5A, bus.Read(0x8000));
    }

    [Theory]
    [InlineData(0, 0x8000, 0x34)]
    [InlineData(1, 0xA000, 0x45)]
    [InlineData(2, 0x8000, 0x56)]
    [InlineData(2, 0xE000, 0x67)]
    public void WriteVisibleRom_ShouldReachCartridge(int mode, uint address, byte value)
    {
        var (bus, _) = NewBus();
        var cart = new FakeCartridge(mode != 0, mode != 2);
        bus.Insert(cart);

        bus.Write(address, value);

        var write = address is >= 0x8000 and <= 0x9FFF ? cart.LastRomlWrite : cart.LastRomhWrite;
        Assert.Equal((ushort)0, write?.Offset);
        Assert.Equal(value, write?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Freeze_ShouldRunCartridgeNmiHandlerOncePerRisingEdge(bool cycleMachine)
    {
        var program = Enumerable.Repeat((byte)0xEA, 0x104).ToArray();
        program[0] = 0x4C; program[1] = 0x00; program[2] = 0xE0; // JMP $E000
        program[0x100] = 0xEE; program[0x101] = 0x00; program[0x102] = 0xC0; // INC $C000
        program[0x103] = 0x40; // RTI
        var roms = C64Machine.CreateTestRoms(program, nmiVector: 0xE100);
        var built = cycleMachine ? C64CycleMachine.Create(roms) : C64Machine.Create(roms);
        var bus = built.Machine.Bus;
        var port = Assert.IsAssignableFrom<IC64ExpansionPort>(bus);
        var cart = new FakeCartridge(false, true);
        port.Insert(cart);
        built.Machine.Run(100, CancellationToken.None);

        port.PressFreeze();
        built.Machine.Run(2_000, CancellationToken.None);
        Assert.Equal(1, bus.Read(0xC000));
        port.PressFreeze();
        built.Machine.Run(2_000, CancellationToken.None);
        Assert.Equal(1, bus.Read(0xC000));
        cart.ReleaseNmi();
        built.Machine.Run(100, CancellationToken.None);
        port.PressFreeze();
        built.Machine.Run(2_000, CancellationToken.None);
        Assert.Equal(2, bus.Read(0xC000));
        Assert.Equal(3, cart.FreezeCount);
    }

    [Fact]
    public void CartridgeInterruptLines_ShouldAggregateIndependently()
    {
        var lines = new C64InterruptLines();
        lines.SetIrq(C64InterruptSource.Vic, true);
        lines.SetIrq(C64InterruptSource.Cartridge, true);
        lines.SetIrq(C64InterruptSource.Vic, false);
        Assert.True(lines.IrqAsserted);
        lines.SetIrq(C64InterruptSource.Cartridge, false);
        Assert.False(lines.IrqAsserted);

        lines.SetNmiSource(C64NmiSource.Restore, true);
        lines.SetNmiSource(C64NmiSource.Cartridge, true);
        lines.SetNmiSource(C64NmiSource.Restore, false);
        Assert.False(lines.NmiPinHigh);
        lines.SetNmiSource(C64NmiSource.Cartridge, false);
        Assert.True(lines.NmiPinHigh);
    }

    [Fact]
    public void Ultimax_ShouldShowRomhAtE000_IoAlways_AndOpenBus()
    {
        var (bus, _) = NewBus();
        bus.Write(0, 0x07);
        bus.Write(0x2000, 0x77);
        bus.Insert(new FakeCartridge(true, false));
        bus.Write(1, 0x00); // LHC=000: w Ultimax bez znaczenia
        Assert.Equal(0x11, bus.Read(0x8000));
        Assert.Equal(0x22, bus.Read(0xE000));
        Assert.Equal(0xFF, bus.Read(0x2000));
        Assert.Equal(0x33, bus.Read(0xDE05));
        bus.Write(0x2000, 0x01); // zapis w otwarty obszar ignorowany
        bus.Write(0x0400, 0x66); // $0000-$0FFF to RAM
        Assert.Equal(0x66, bus.Read(0x0400));
    }

    [Fact]
    public void Io1Io2_ShouldReachCartridgeWithOffset_AndBeOpenWithoutOne()
    {
        var (bus, _) = NewBus();
        var cart = new FakeCartridge(false, true);
        Assert.Equal(0xFF, bus.Read(0xDE05));
        bus.Insert(cart);
        Assert.Equal(0x33, bus.Read(0xDE05));
        Assert.Equal(0x44, bus.Read(0xDF07));
        Assert.Equal(5, cart.Io1Offset);
        Assert.Equal(7, cart.Io2Offset);
    }

    [Fact]
    public void HotPlug_Ultimax_ShouldResetCpuThroughRomhVector()
    {
        var (bus, machine) = NewBus();
        var chip = new byte[0x2000];
        chip[0x1FFC] = 0x23; chip[0x1FFD] = 0xE1; // wektor RESET $E123
        chip[0x0123] = 0x4C; chip[0x0124] = 0x23; chip[0x0125] = 0xE1; // JMP $E123 (pętla)
        var image = new CrtImage(0, false, true, "u", [new CrtChip(0, 0xE000, chip)]);
        bus.Insert(C64Cartridges.Create(image));
        machine.Run(10, CancellationToken.None);
        Assert.Equal(0xE123u, machine.Cpu.ProgramCounter);
    }

    private static byte[] BuildCrt(int type, bool exrom, bool game, params (int Bank, int Load, int Size, byte Fill)[] chips)
    {
        var data = new List<byte>();
        var header = new byte[0x40];
        Encoding.ASCII.GetBytes("C64 CARTRIDGE   ").CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0x10), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0x14), 0x0100);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0x16), (ushort)type);
        header[0x18] = (byte)(exrom ? 0 : 1);
        header[0x19] = (byte)(game ? 0 : 1);
        Encoding.ASCII.GetBytes("TEST").CopyTo(header, 0x20);
        data.AddRange(header);
        foreach (var (bank, load, size, fill) in chips)
        {
            var packet = new byte[16 + size];
            Encoding.ASCII.GetBytes("CHIP").CopyTo(packet, 0);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), (uint)packet.Length);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(10), (ushort)bank);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(12), (ushort)load);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(14), (ushort)size);
            Array.Fill(packet, fill, 16, size);
            data.AddRange(packet);
        }
        return [.. data];
    }

    private static byte[] BuildEasyFlashCrt(params (int Bank, int Load, int Size, byte Fill)[] chips)
    {
        var data = BuildCrt(32, false, true, chips);
        for (var offset = 0x40; offset < data.Length;)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 8), 2);
            offset += (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4));
        }
        return data;
    }

    [Fact]
    public void Crt_16KSinglePacket_ShouldSplitIntoRomlAndRomh()
    {
        var chip = new byte[0x4000];
        chip[0] = 1; chip[0x2000] = 2;
        var cart = C64Cartridges.Create(new CrtImage(0, true, true, "x", [new CrtChip(0, 0x8000, chip)]));
        Assert.Equal(1, cart.ReadRoml(0));
        Assert.Equal(2, cart.ReadRomh(0));
        Assert.True(cart.Game && cart.Exrom);
    }

    [Theory]
    [InlineData(0x2000, false)]
    [InlineData(0x4000, true)]
    public void Load_ShouldTreatRawBinAsType0WithMappingFromSize(int size, bool sixteenKb)
    {
        var path = Path.Combine(Path.GetTempPath(), $"c64-cart-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)0xA9, size).ToArray());
        try
        {
            var cart = CrtFile.Load(path);
            Assert.Equal(0, cart.HardwareType);
            Assert.Equal(Path.GetFileNameWithoutExtension(path), cart.Name);
            Assert.Equal(sixteenKb, cart.Game);
            Assert.True(cart.Exrom);
            Assert.Equal(0xA9, cart.ReadRoml(0));
            if (sixteenKb) Assert.Equal(0xA9, cart.ReadRomh(0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_ShouldRejectUnsupportedRawBinSize()
    {
        var path = Path.Combine(Path.GetTempPath(), $"c64-cart-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, new byte[0x1000]);
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => CrtFile.Load(path));
            Assert.Contains("8 KB lub 16 KB", ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Crt_Parse_ShouldReadHeaderAndChips()
    {
        var image = CrtFile.Parse(BuildCrt(0, true, false, (0, 0x8000, 0x2000, 0xAB)));
        Assert.Equal("TEST", image.Name);
        Assert.True(image.Exrom);
        Assert.False(image.Game);
        Assert.Equal(0xAB, Assert.Single(image.Chips).Data[0]);
    }

    [Fact]
    public void Crt_Parse_ShouldRejectBadFiles()
    {
        Assert.Throws<InvalidDataException>(() => CrtFile.Parse(new byte[100]));
        var good = BuildCrt(0, true, false, (0, 0x8000, 0x2000, 1));
        Assert.Throws<InvalidDataException>(() => CrtFile.Parse(good.AsSpan()[..^10]));                  // ucięty CHIP
        Assert.Throws<InvalidDataException>(() => CrtFile.Parse(BuildCrt(0, true, false)));      // zero pakietów
        Assert.Throws<InvalidDataException>(() => CrtFile.Parse(BuildCrt(0, true, false, (0, 0x1000, 0x2000, 1)))); // zły adres
        var ex = Assert.Throws<InvalidDataException>(() => C64Cartridges.Create(CrtFile.Parse(BuildCrt(33, true, false, (0, 0x8000, 0x2000, 1)))));
        Assert.Equal("Nieobsługiwany typ kartridża 33 (typ 33). Obsługiwane: 0 (Normal), 1 (Action Replay), 3 (Final Cartridge III), 4 (Simons' BASIC), 5 (Ocean), 7 (Fun Play / Power Play), 8 (Super Games), 10 (Epyx FastLoad), 11 (Westermann Learning), 12 (Rex Utility), 15 (C64 Game System / System 3), 16 (Warp Speed), 17 (Dinamic), 18 (Zaxxon / Super Zaxxon), 19 (Magic Desk), 21 (Comal-80), 32 (EasyFlash), 63 (ZIPP-CODE 48).", ex.Message);
        Assert.Equal([0, 1, 3, 4, 5, 7, 8, 10, 11, 12, 15, 16, 17, 18, 19, 21, 32, 63], C64Cartridges.SupportedTypes.ToArray());
    }

    [Fact]
    public void Crt_ShouldAcceptShortHeaderLength()
    {
        var data = BuildCrt(0, true, false, (0, 0x8000, 0x2000, 1));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0x10), 0x20);
        Assert.Single(CrtFile.Parse(data).Chips);
    }

    [Fact]
    public void Mappers_ShouldSwitchBanksAndLines()
    {
        var ocean = C64Cartridges.Create(CrtFile.Parse(BuildCrt(5, true, true, (0, 0x8000, 0x2000, 0x10), (3, 0x8000, 0x2000, 0x13))));
        Assert.Equal(0x10, ocean.ReadRoml(0));
        ocean.WriteIo1(0, 0x83);
        Assert.Equal(0x13, ocean.ReadRoml(0));
        Assert.Equal(0x13, ocean.ReadRomh(0));
        ocean.Reset();
        Assert.Equal(0x10, ocean.ReadRoml(0));

        var desk = C64Cartridges.Create(CrtFile.Parse(BuildCrt(19, true, false, (0, 0x8000, 0x2000, 1), (5, 0x8000, 0x2000, 5))));
        desk.WriteIo1(0, 0x05);
        Assert.Equal(5, desk.ReadRoml(0));
        desk.WriteIo1(0, 0x85);
        Assert.False(desk.Exrom);

        var simons = C64Cartridges.Create(CrtFile.Parse(BuildCrt(4, true, true, (0, 0x8000, 0x4000, 1))));
        simons.ReadIo1(0);
        Assert.False(simons.Game);
        simons.WriteIo1(0, 0);
        Assert.True(simons.Game);

        var epyx = C64Cartridges.Create(CrtFile.Parse(BuildCrt(10, true, false, (0, 0x8000, 0x2000, 0x77))));
        Assert.True(epyx.Exrom);
        epyx.Advance(513);
        Assert.False(epyx.Exrom);
        epyx.ReadIo1(0);
        Assert.True(epyx.Exrom);
        Assert.Equal(0x77, epyx.ReadIo2(5));
    }

    [Fact]
    public void ActionReplay_ShouldSwitchBanksAndExposeRamThroughRomlAndIo2()
    {
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(1, false, false,
            (0, 0x8000, 0x2000, 0x10), (1, 0x8000, 0x2000, 0x11),
            (2, 0x8000, 0x2000, 0x12), (3, 0x8000, 0x2000, 0x13))));

        Assert.Equal(0x10, cart.ReadRoml(0));
        cart.WriteIo1(0, 0x18);
        Assert.Equal(0x13, cart.ReadRoml(0));
        Assert.Equal(0x13, cart.ReadRomh(0));
        Assert.Equal(0x13, cart.ReadIo2(0));

        cart.WriteIo1(0, 0x38); // bank 3, RAM visible in ROML and IO2
        cart.WriteRoml(0x0123, 0xA5);
        cart.WriteIo2(0x7F, 0x5A);
        Assert.Equal(0xA5, cart.ReadRoml(0x0123));
        Assert.Equal(0x5A, cart.ReadIo2(0x7F));
        Assert.Equal(0x13, cart.ReadRomh(0));
    }

    [Fact]
    public void ActionReplay_FreezeUsesUltimaxRamAndRegisterCanReleaseIt()
    {
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(1, false, false,
            (0, 0x8000, 0x2000, 0x10), (1, 0x8000, 0x2000, 0x11),
            (2, 0x8000, 0x2000, 0x12), (3, 0x8000, 0x2000, 0x13))));

        cart.Freeze();
        Assert.True(cart.Nmi);
        Assert.True(cart.Game);
        Assert.False(cart.Exrom);
        Assert.Equal(0, cart.ReadRoml(0));
        cart.WriteRoml(0x1F00, 0xA5); // RAM w oknie ROML; ostatnia strona widoczna jest też w IO2 ($DF00)
        Assert.Equal(0xA5, cart.ReadRoml(0x1F00));
        Assert.Equal(0xA5, cart.ReadIo2(0));

        cart.WriteIo1(0, 0x40); // Return to the normal 8 KB mapping and release NMI.
        Assert.False(cart.Nmi);
        Assert.False(cart.Game);
        Assert.True(cart.Exrom);
        Assert.Equal(0x10, cart.ReadRoml(0));

        cart.WriteIo1(0, 0x04); // Disable Action Replay's IO windows.
        Assert.Equal(0xFF, cart.ReadIo1(0));
        Assert.Equal(0xFF, cart.ReadIo2(0));
    }

    [Fact]
    public void FinalCartridge3_ShouldSelectSixteenKilobyteBanksAndDriveLines()
    {
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(3, false, false,
            (0, 0x8000, 0x4000, 0x20), (1, 0x8000, 0x4000, 0x21),
            (2, 0x8000, 0x4000, 0x22), (3, 0x8000, 0x4000, 0x23))));

        Assert.True(cart.Game);
        Assert.True(cart.Exrom);
        Assert.Equal(0x20, cart.ReadRoml(0));
        Assert.Equal(0x20, cart.ReadRomh(0));
        Assert.Equal(0x20, cart.ReadIo1(0));
        Assert.Equal(0x20, cart.ReadIo2(0));

        cart.WriteIo2(0xFF, 0x53); // Bank 3, GAME active, EXROM high, NMI released.
        Assert.Equal(0x23, cart.ReadRoml(0));
        Assert.Equal(0x23, cart.ReadRomh(0));
        Assert.True(cart.Game);
        Assert.False(cart.Exrom);
        Assert.False(cart.Nmi);

        cart.Freeze();
        Assert.True(cart.Nmi);
        Assert.True(cart.Game);
        Assert.False(cart.Exrom);
        Assert.Equal(0x23, cart.ReadRomh(0));
        cart.WriteIo2(0xFF, 0xF1); // Select bank 1 and hide the register.
        cart.WriteIo2(0xFF, 0x40);
        Assert.Equal(0x21, cart.ReadRoml(0));
        cart.Freeze();
        Assert.True(cart.Nmi);
        cart.WriteIo2(0xFF, 0x40);
        Assert.False(cart.Nmi);
    }

    [Fact]
    public void FinalCartridge3_ShouldRejectNonstandardChipLayout()
    {
        var image = new CrtImage(3, false, false, "FC3", [new CrtChip(0, 0x8000, new byte[0x4000])]);
        var error = Assert.Throws<InvalidDataException>(() => C64Cartridges.Create(image));
        Assert.Contains("czterech pakietów CHIP po 16 KB", error.Message);
    }

    [Fact]
    public void FunPlay_ShouldDecodeDe00IntoSixteenRomBanks()
    {
        int[] bankIds = [0, 8, 16, 24, 32, 40, 48, 56, 1, 9, 17, 25, 33, 41, 49, 57];
        var chips = new (int Bank, int Load, int Size, byte Fill)[bankIds.Length];
        for (var index = 0; index < bankIds.Length; index++)
            chips[index] = (bankIds[index], 0x8000, 0x2000, (byte)(0x40 + index));
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(7, true, false, chips)));

        Assert.Equal("Fun Play / Power Play", CrtFile.TypeName(7));
        Assert.Equal(0x40, cart.ReadRoml(0));
        cart.WriteIo1(0, 0x09); // Selektor $09 to CRT bank 9, czyli pozycja ROM 9 (bank = bity 3-5 | bit 0 << 3).
        Assert.Equal(0x49, cart.ReadRoml(0));
        cart.WriteIo1(0, 0x01); // Selektor $01 to CRT bank 1, czyli pozycja ROM 8.
        Assert.Equal(0x48, cart.ReadRoml(0));
        Assert.True(cart.Exrom);
        Assert.False(cart.Game);
        cart.Reset();
        Assert.Equal(0x40, cart.ReadRoml(0));
    }

    [Fact]
    public void C64GameSystem_ShouldSelectBankByIo1AddressOnReadAndWrite()
    {
        var chips = new (int Bank, int Load, int Size, byte Fill)[64];
        for (var bank = 0; bank < chips.Length; bank++)
            chips[bank] = (bank, 0x8000, 0x2000, (byte)(0x40 + bank));
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(15, true, false, chips)));

        Assert.Equal("C64 Game System / System 3", CrtFile.TypeName(15));
        Assert.Equal(0x40, cart.ReadRoml(0));
        cart.WriteIo1(0x2B, 0xFF);
        Assert.Equal(0x6B, cart.ReadRoml(0));
        Assert.Equal(0xFF, cart.ReadIo1(0x3F));
        Assert.Equal(0x7F, cart.ReadRoml(0));
        Assert.True(cart.Exrom);
        Assert.False(cart.Game);
        cart.Reset();
        Assert.Equal(0x40, cart.ReadRoml(0));
    }

    [Fact]
    public void SuperGames_ShouldBank16KbAndDisableOrLockUntilReset()
    {
        var chips = Enumerable.Range(0, 4).Select(bank => (bank, 0x8000, 0x4000, (byte)(0x40 + bank))).ToArray();
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(8, true, true, chips)));

        Assert.Equal("Super Games", CrtFile.TypeName(8));
        Assert.True(cart.Game && cart.Exrom);
        Assert.Equal(0x40, cart.ReadRoml(0));
        Assert.Equal(0x40, cart.ReadRomh(0));
        cart.WriteIo2(0, 0x02);
        Assert.Equal(0x42, cart.ReadRoml(0));
        Assert.Equal(0x42, cart.ReadRomh(0));

        cart.WriteIo2(0, 0x04);
        Assert.False(cart.Game || cart.Exrom);
        cart.Reset();
        cart.WriteIo2(0, 0x0F); // bank 3, cartridge off, write-protect latch
        cart.WriteIo2(0, 0x00);
        Assert.Equal(0x43, cart.ReadRoml(0));
        Assert.False(cart.Game || cart.Exrom);
        cart.Reset();
        Assert.True(cart.Game && cart.Exrom);
        Assert.Equal(0x40, cart.ReadRoml(0));
    }

    [Fact]
    public void Dinamic_ShouldSelectBankByReadingIo1Address()
    {
        var chips = Enumerable.Range(0, 16).Select(bank => (bank, 0x8000, 0x2000, (byte)(0x40 + bank))).ToArray();
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(17, true, false, chips)));

        Assert.Equal("Dinamic", CrtFile.TypeName(17));
        Assert.Equal(0x40, cart.ReadRoml(0));
        Assert.Equal(0xFF, cart.ReadIo1(0x0D));
        Assert.Equal(0x4D, cart.ReadRoml(0));
        Assert.True(cart.Exrom);
        Assert.False(cart.Game);
        cart.Reset();
        Assert.Equal(0x40, cart.ReadRoml(0));
    }

    [Fact]
    public void WarpSpeed_ShouldMirrorIoWindowsAndToggleRomVisibility()
    {
        var rom = new byte[0x4000];
        rom[0] = 0xA1;
        rom[0x2000] = 0xB2;
        rom[0x1E00] = 0xC3;
        rom[0x1F00] = 0xD4;
        var image = new CrtImage(16, true, true, "Warp Speed", [new CrtChip(0, 0x8000, rom)]);
        var cart = C64Cartridges.Create(image);

        Assert.Equal("Warp Speed", CrtFile.TypeName(16));
        Assert.Equal(0xA1, cart.ReadRoml(0));
        Assert.Equal(0xB2, cart.ReadRomh(0));
        Assert.Equal(0xC3, cart.ReadIo1(0));
        Assert.Equal(0xD4, cart.ReadIo2(0));
        cart.WriteIo2(0, 0);
        Assert.False(cart.Game || cart.Exrom);
        cart.WriteIo1(0, 0);
        Assert.True(cart.Game && cart.Exrom);
        cart.WriteIo2(0, 0);
        cart.Reset();
        Assert.True(cart.Game && cart.Exrom);
    }

    [Fact]
    public void Westermann_ShouldDisableOnIo2ReadAndReenableOnReset()
    {
        var rom = Enumerable.Repeat((byte)0xA7, 0x4000).ToArray();
        var image = new CrtImage(11, true, true, "Westermann Learning", [new CrtChip(0, 0x8000, rom)]);
        var cart = C64Cartridges.Create(image);

        Assert.Equal("Westermann Learning", CrtFile.TypeName(11));
        Assert.True(cart.Game && cart.Exrom);
        Assert.Equal(0xA7, cart.ReadRoml(0));
        Assert.Equal(0xFF, cart.ReadIo2(0xA7));
        Assert.False(cart.Game || cart.Exrom);
        cart.Reset();
        Assert.True(cart.Game && cart.Exrom);
        Assert.Equal(0xA7, cart.ReadRoml(0));
    }

    [Fact]
    public void RexUtility_ShouldSelectRomVisibilityFromIo2Address()
    {
        var cart = C64Cartridges.Create(new CrtImage(12, false, true, "Rex Utility", [new CrtChip(0, 0x8000, Enumerable.Repeat((byte)0xB6, 0x2000).ToArray())]));
        Assert.Equal("Rex Utility", CrtFile.TypeName(12));
        Assert.True(cart.Game && !cart.Exrom);
        cart.ReadIo2(0xBF);
        Assert.False(cart.Game || cart.Exrom);
        cart.ReadIo2(0xC0);
        Assert.True(cart.Game && !cart.Exrom);
        Assert.Equal(0xB6, cart.ReadRoml(0));
    }

    [Fact]
    public void ZippCode48_ShouldToggleRomAndMirrorLastIo1Page()
    {
        var rom = Enumerable.Repeat((byte)0xC8, 0x2000).ToArray();
        rom[0x1E03] = 0xD9;
        var cart = C64Cartridges.Create(new CrtImage(63, true, false, "ZIPP-CODE 48", [new CrtChip(0, 0x8000, rom)]));
        Assert.Equal("ZIPP-CODE 48", CrtFile.TypeName(63));
        Assert.Equal(0xD9, cart.ReadIo1(0x03));
        Assert.True(cart.Game && !cart.Exrom);
        cart.ReadIo2(0);
        Assert.False(cart.Game || cart.Exrom);
        Assert.Equal(0xC8, cart.ReadRoml(0));
    }

    [Fact]
    public void Zaxxon_ShouldMirrorFourKilobyteRomlAndSelectRomhByReadWindow()
    {
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(18, true, true,
            (0, 0x8000, 0x1000, 0xA0),
            (0, 0xA000, 0x2000, 0xB0),
            (1, 0xA000, 0x2000, 0xB1))));

        Assert.Equal("Zaxxon / Super Zaxxon", CrtFile.TypeName(18));
        Assert.Equal(0xA0, cart.ReadRoml(0x0123));
        Assert.Equal(0xA0, cart.ReadRoml(0x1123));
        Assert.Equal(0xB1, cart.ReadRomh(0));
        Assert.Equal(0xA0, cart.ReadRoml(0x0FFF));
        Assert.Equal(0xB0, cart.ReadRomh(0));
        Assert.True(cart.Game);
        Assert.True(cart.Exrom);
    }

    [Fact]
    public void Comal80_ShouldSelectOneOfFourSixteenKilobyteBanks()
    {
        var cart = C64Cartridges.Create(CrtFile.Parse(BuildCrt(21, true, true,
            (0, 0x8000, 0x4000, 0x40), (1, 0x8000, 0x4000, 0x41),
            (2, 0x8000, 0x4000, 0x42), (3, 0x8000, 0x4000, 0x43))));

        Assert.Equal("Comal-80", CrtFile.TypeName(21));
        Assert.Equal(0x40, cart.ReadRoml(0));
        Assert.Equal(0x40, cart.ReadRomh(0));
        cart.WriteIo1(0xFF, 0x02);
        Assert.Equal(0x42, cart.ReadRoml(0));
        Assert.Equal(0x42, cart.ReadRomh(0));
        cart.WriteIo1(0, 0x07);
        Assert.Equal(0x43, cart.ReadRoml(0));
        cart.Reset();
        Assert.Equal(0x40, cart.ReadRoml(0));
    }

    [Fact]
    public void EasyFlash_ShouldSelectBankControlLinesAndIo2Ram()
    {
        var chips = new (int Bank, int Load, int Size, byte Fill)[128];
        for (var bank = 0; bank < 64; bank++)
        {
            chips[bank * 2] = (bank, 0x8000, 0x2000, (byte)bank);
            chips[bank * 2 + 1] = (bank, 0xA000, 0x2000, (byte)(0x80 + bank));
        }
        var image = CrtFile.Parse(BuildEasyFlashCrt(chips));
        Assert.All(image.Chips, static chip => Assert.Equal(2, chip.ChipType));
        var cart = C64Cartridges.Create(image);

        Assert.Equal(0x00, cart.ReadRoml(0));
        Assert.Equal(0x80, cart.ReadRomh(0));
        cart.WriteIo1(0, 0x2A);
        Assert.Equal(0x2A, cart.ReadRoml(0));
        Assert.Equal(0xAA, cart.ReadRomh(0));
        cart.WriteIo1(2, 0x87); // LED, explicit GAME/EXROM: 16K mapping.
        Assert.True(cart.Game);
        Assert.True(cart.Exrom);
        Assert.True(cart.Led);
        cart.WriteIo1(2, 0x06); // 8K mapping.
        Assert.False(cart.Game);
        Assert.True(cart.Exrom);
        cart.WriteIo1(2, 0x04); // Cartridge off.
        Assert.False(cart.Game);
        Assert.False(cart.Exrom);
        cart.WriteIo2(0x42, 0x5A);
        Assert.Equal(0x5A, cart.ReadIo2(0x42));
        cart.Reset();
        Assert.Equal(0, cart.ReadRoml(0));
        Assert.True(cart.Game);
        Assert.False(cart.Exrom);

        var (bus, _) = NewBus();
        bus.Insert(cart);
        Assert.Equal(0x00, bus.Read(0x8000));
        Assert.Equal(0x80, bus.Read(0xE000)); // Reset enters Ultimax.
        bus.Write(0xDE00, 0x2A);
        Assert.Equal(0x2A, bus.Read(0x8000));
        Assert.Equal(0xAA, bus.Read(0xE000));

        bus.Write(0xDE02, 0x06); // M=1, X=1, G=0: 8K.
        Assert.Equal(0x2A, bus.Read(0x8000));
        Assert.Equal(0xBA, bus.Read(0xA000)); // BASIC remains visible.
        Assert.Equal(0xEE, bus.Read(0xE000)); // KERNAL remains visible.
        bus.Write(0xDE02, 0x07); // 16K.
        Assert.Equal(0xAA, bus.Read(0xA000));
        Assert.Equal(0xEE, bus.Read(0xE000));
        bus.Write(0xDE02, 0x02); // M=0: GAME comes from the Boot jumper; EXROM low selects 16K.
        Assert.Equal(0xAA, bus.Read(0xA000));
        Assert.Equal(0xEE, bus.Read(0xE000));
        bus.Write(0xDE02, 0x04); // 100: cartridge ROM off.
        bus.Write(0x8000, 0x5C);
        Assert.Equal(0x5C, bus.Read(0x8000));
        bus.Write(0xDF42, 0xA5);
        Assert.Equal(0xA5, bus.Read(0xDF42)); // IO2 RAM stays available when ROM is off.
    }
}
