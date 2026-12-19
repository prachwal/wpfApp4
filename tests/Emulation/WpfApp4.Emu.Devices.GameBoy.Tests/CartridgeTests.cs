using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class CartridgeTests
{
    [Fact]
    public void Mbc3_RtcPreservesInvalidRegisterValuesAndWrapsWithoutCarry()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x0F, 0));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 0x08);
        cartridge.Write(0xA000, 0xFF);
        cartridge.Write(0x4000, 0x09);
        cartridge.Write(0xA000, 0xFF);
        cartridge.Write(0x4000, 0x0A);
        cartridge.Write(0xA000, 0xFF);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        Assert.Equal(31, cartridge.Read(0xA000));
        cartridge.Write(0x4000, 0x09);
        Assert.Equal(63, cartridge.Read(0xA000));
        cartridge.Write(0x4000, 0x08);
        Assert.Equal(63, cartridge.Read(0xA000));
        cartridge.TickRtc(4_194_304);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        Assert.Equal(0, cartridge.Read(0xA000));
        cartridge.Write(0x4000, 0x09);
        Assert.Equal(63, cartridge.Read(0xA000));
    }

    [Fact]
    public void Mbc3_WritingSecondsResetsSubsecondCounter()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x0F, 0));
        cartridge.Write(0x0000, 0x0A);
        cartridge.TickRtc(3_000_000);
        cartridge.Write(0x4000, 0x08);
        cartridge.Write(0xA000, 12);
        cartridge.TickRtc(2_000_000);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        Assert.Equal(12, cartridge.Read(0xA000));
        cartridge.TickRtc(2_194_304);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        Assert.Equal(13, cartridge.Read(0xA000));
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    public void RomRamCartridges_ExposeRamWithoutMapperEnable(int type)
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, (byte)type, 2));

        cartridge.Write(0xA000, 0x5A);

        Assert.Equal(0x5A, cartridge.Read(0xA000));
        Assert.Equal(type == 0x09, cartridge.HasBattery);
    }

    [Fact]
    public void Mbc3_InvalidRamRtcSelectors_ReadOpenBusAndIgnoreWrites()
    {
        var cartridge = new GameBoyCartridge(CreateRom(4, 0x10, 3));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 4);
        cartridge.Write(0xA000, 0xA5);
        Assert.Equal(0xFF, cartridge.Read(0xA000));

        cartridge.Write(0x4000, 0);
        Assert.Equal(0, cartridge.Read(0xA000));
        cartridge.Write(0x4000, 0x0D);
        Assert.Equal(0xFF, cartridge.Read(0xA000));
    }

    [Fact]
    public void Mbc3_RtcLatchKeepsStableSnapshotUntilNextZeroToOneSequence()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x0F, 0));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 0x08);
        cartridge.Write(0xA000, 59);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);

        cartridge.TickRtc(4_194_304);
        Assert.Equal(59, cartridge.Read(0xA000));
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        Assert.Equal(0, cartridge.Read(0xA000));
    }

    [Fact]
    public void Mbc5Rumble_UsesThreeRamBankBitsAndExposesMotorLine()
    {
        var cartridge = new GameBoyCartridge(CreateRom(8, 0x1E, 3));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 0x0B);
        Assert.True(cartridge.HasRumble);
        Assert.True(cartridge.RumbleActive);
        cartridge.Write(0xA000, 0x73);

        cartridge.Write(0x4000, 0x03);
        Assert.False(cartridge.RumbleActive);
        Assert.Equal(0x73, cartridge.Read(0xA000));
    }

    [Fact]
    public void OutOfRangeBankDoesNotAliasAnUnrelatedBank()
    {
        var cartridge = new GameBoyCartridge(CreateRom(72, 0x19, 0));
        cartridge.Write(0x2000, 73);

        Assert.Equal(0xFF, cartridge.Read(0x4000));
    }

    [Fact]
    public void MissingPowerOfTwoRomBankAddressLinesMirrorThePresentBanks()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x19, 0));
        cartridge.Write(0x2000, 3);

        Assert.Equal(1, cartridge.Read(0x4000));
    }

    [Fact]
    public void CaptureRestore_PreservesMapperRamAndLatchedRtc()
    {
        var cartridge = new GameBoyCartridge(CreateRom(4, 0x10, 3));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 2);
        cartridge.Write(0xA000, 0x61);
        cartridge.Write(0x4000, 0x08);
        cartridge.Write(0xA000, 37);
        cartridge.TickRtc(12_345);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        var state = cartridge.CaptureState();

        cartridge.Write(0xA000, 0x99);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        cartridge.RestoreState(state);

        cartridge.Write(0x4000, 0x08);
        Assert.Equal(37, cartridge.Read(0xA000));
        cartridge.Write(0x4000, 2);
        Assert.Equal(0x61, cartridge.Read(0xA000));
        cartridge.TickRtc(4_194_304 - 12_345);
        cartridge.Write(0x6000, 0);
        cartridge.Write(0x6000, 1);
        cartridge.Write(0x4000, 0x08);
        Assert.Equal(38, cartridge.Read(0xA000));
    }

    [Fact]
    public void BatteryPayload_PreservesRamAndRtcAndRejectsMismatchedCartridge()
    {
        var source = new GameBoyCartridge(CreateRom(2, 0x10, 3));
        source.Write(0x0000, 0x0A);
        source.Write(0x4000, 0);
        source.Write(0xA123, 0xC7);
        source.Write(0x4000, 0x08);
        source.Write(0xA000, 42);
        source.TickRtc(1_234);
        source.Write(0x6000, 0);
        source.Write(0x6000, 1);
        var battery = source.CopyBatteryState();

        var restored = new GameBoyCartridge(CreateRom(2, 0x10, 3));
        restored.LoadBatteryState(battery);
        restored.Write(0x0000, 0x0A);
        restored.Write(0x4000, 0);
        Assert.Equal(0xC7, restored.Read(0xA123));
        restored.Write(0x4000, 0x08);
        Assert.Equal(42, restored.Read(0xA000));

        var wrongRamSize = new GameBoyCartridge(CreateRom(2, 0x10, 2));
        Assert.Throws<ArgumentException>(() => wrongRamSize.LoadBatteryState(battery));
    }

    [Fact]
    public void RawRamLoadRequiresExactLengthAndCopiesInput()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x09, 2));
        var ram = new byte[cartridge.RamSize];
        ram[17] = 0xA6;
        cartridge.LoadRam(ram);
        ram[17] = 0;

        Assert.Equal(0xA6, cartridge.Read(0xA011));
        Assert.Throws<ArgumentException>(() => cartridge.LoadRam(new byte[1]));
    }

    [Fact]
    public void TwoKilobyteCartridgeRamIsMirroredAcrossTheRamWindow()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x08, 1));
        cartridge.Write(0xA000, 0x4D);

        Assert.Equal(0x4D, cartridge.Read(0xA800));
        Assert.Equal(0x4D, cartridge.Read(0xB800));
    }

    [Fact]
    public void RestoreState_RejectsCorruptStateWithoutChangingRam()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x09, 2));
        cartridge.Write(0xA000, 0x33);
        var invalid = cartridge.CaptureState();
        invalid[4] = 0xFF;

        Assert.Throws<ArgumentException>(() => cartridge.RestoreState(invalid));
        Assert.Equal(0x33, cartridge.Read(0xA000));
    }

    private static byte[] CreateRom(int banks, byte type, byte ramSize)
    {
        var rom = new byte[banks * 0x4000];
        for (var bank = 0; bank < banks; bank++) rom.AsSpan(bank * 0x4000, 0x4000).Fill((byte)bank);
        rom[0x147] = type;
        rom[0x148] = banks switch { 2 => 0, 4 => 1, 8 => 2, 72 => 0x52, _ => throw new ArgumentOutOfRangeException(nameof(banks)) };
        rom[0x149] = ramSize;
        return rom;
    }
}
