using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class InterruptCartridgeTests
{
    [Fact]
    public void InterruptController_MasksAndAcknowledgesOnlyFiveSources()
    {
        var interrupts = new GameBoyInterruptController();
        interrupts.WriteEnable(0xFF);
        interrupts.WriteRequest(0xA5);
        Assert.Equal(5, interrupts.Pending);
        Assert.Equal(0xE5, interrupts.ReadRequest());
        interrupts.Clear(GameBoyInterrupt.VBlank);
        Assert.Equal(4, interrupts.Pending);
        interrupts.Reset();
        Assert.Equal(0, interrupts.Pending);
    }

    [Fact]
    public void Mbc1_ChangesRomBankAndSwitchesRamBanks()
    {
        var cartridge = new GameBoyCartridge(CreateRom(4, 0x03, 0x03));
        Assert.Equal(1, cartridge.Read(0x4000));
        cartridge.Write(0x2000, 2);
        Assert.Equal(2, cartridge.Read(0x4000));

        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x6000, 1);
        cartridge.Write(0x4000, 1);
        cartridge.Write(0xA000, 0x51);
        cartridge.Write(0x4000, 0);
        cartridge.Write(0xA000, 0x27);
        cartridge.Write(0x4000, 1);
        Assert.Equal(0x51, cartridge.Read(0xA000));
        Assert.True(cartridge.HasBattery);
    }

    [Fact]
    public void Mbc1_WholeLowRegisterWindowAndMode1KeepTheSelectedUpperBank()
    {
        var cartridge = new GameBoyCartridge(CreateRom(8, 0x01, 0));
        cartridge.Write(0x3FFF, 5); // $2000-$3FFF is one register (Pan Docs, MBC1)
        Assert.Equal(5, cartridge.Read(0x4000));

        cartridge.Write(0x6000, 1); // mode 1 changes $0000 and RAM, not the $4000 window
        Assert.Equal(5, cartridge.Read(0x4000));
    }

    [Fact]
    public void Mbc2_StoresOnlyLowFourBitsInInternalRam()
    {
        var cartridge = new GameBoyCartridge(CreateRom(2, 0x06, 0));
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0xA123, 0xAB);
        Assert.Equal(0xFB, cartridge.Read(0xA123));
        Assert.Equal(512, cartridge.RamSize);
    }

    [Fact]
    public void Mbc2_DecodesAddressBitEightAcrossBothWriteRanges()
    {
        var cartridge = new GameBoyCartridge(CreateRom(8, 0x06, 0));
        cartridge.Write(0x2100, 3);
        Assert.Equal(3, cartridge.Read(0x4000));
        cartridge.Write(0x0100, 5);
        Assert.Equal(5, cartridge.Read(0x4000));
        cartridge.Write(0x2000, 0x0A);
        cartridge.Write(0xA000, 7);
        Assert.Equal(0xF7, cartridge.Read(0xA000));
        cartridge.Write(0x3E00, 0);
        Assert.Equal(0xFF, cartridge.Read(0xA000));
        Assert.Equal(5, cartridge.Read(0x4000));
        cartridge.Write(0x0000, 0xFA);
        Assert.Equal(0xF7, cartridge.Read(0xA000));
    }

    [Fact]
    public void RejectsTruncatedAndUnsupportedCartridges()
    {
        Assert.Throws<ArgumentException>(() => new GameBoyCartridge(new byte[0x100]));
        var unsupported = CreateRom(2, 0xFC, 0);
        Assert.Throws<NotSupportedException>(() => new GameBoyCartridge(unsupported));
    }

    private static byte[] CreateRom(int banks, byte type, byte ramSize)
    {
        var rom = new byte[banks * 0x4000];
        for (var bank = 0; bank < banks; bank++) rom.AsSpan(bank * 0x4000, 0x4000).Fill((byte)bank);
        rom[0x134] = (byte)'T';
        rom[0x147] = type;
        rom[0x148] = banks switch { 2 => 0, 4 => 1, 8 => 2, _ => throw new ArgumentOutOfRangeException(nameof(banks)) };
        rom[0x149] = ramSize;
        return rom;
    }
}
