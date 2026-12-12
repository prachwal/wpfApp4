using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>Battery-backed PRG-RAM of the mappers: which headers get it, its size, and the dirty flag set by writes.</summary>
public sealed class BatteryRamMapperTests
{
    private const int K8 = 8 * 1024;
    private const int K32 = 32 * 1024;

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void Mapper_Without_Battery_Has_No_Battery_Ram(int id)
    {
        var mapper = NesMapperFactory.Create(Image(id, prgRam: K8, prgNvram: 0, battery: false));

        Assert.Null(mapper.BatteryRam);
        mapper.CpuWrite(0x6000, 0x55);
        Assert.False(mapper.BatteryDirty);
        Assert.Equal(0x55, Read(mapper, 0x6000)); // the volatile PRG-RAM still works
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void Battery_Ram_Is_Dirty_Only_After_A_Write_To_It(int id)
    {
        var mapper = NesMapperFactory.Create(Image(id, prgRam: K8, prgNvram: 0, battery: true));

        Assert.NotNull(mapper.BatteryRam);
        Assert.Equal(K8, mapper.BatteryRam!.Length);
        Assert.False(mapper.BatteryDirty);

        mapper.CpuWrite(0x5FFF, 0x12); // below the PRG-RAM window: not battery RAM
        Assert.False(mapper.BatteryDirty);

        mapper.CpuWrite(0x6010, 0x34);
        Assert.True(mapper.BatteryDirty);
        Assert.Equal(0x34, mapper.BatteryRam![0x10]);

        mapper.ClearBatteryDirty();
        Assert.False(mapper.BatteryDirty);
    }

    [Fact]
    public void Ines1_Battery_Header_Backs_The_Whole_Prg_Ram()
    {
        // Byte 8 = 0: 8 KiB PRG-RAM by the iNES 1.0 rule; flags6 bit 1 = battery.
        var mapper = NesMapperFactory.Create(NesCartridge.Parse(Header(flags6: 0x02, flags7: 0x00, byte8: 0, byte10: 0)));

        Assert.NotNull(mapper.BatteryRam);
        Assert.Equal(K8, mapper.BatteryRam!.Length);
    }

    [Fact]
    public void Ines1_Without_Battery_Bit_Has_No_Battery_Ram()
    {
        var mapper = NesMapperFactory.Create(NesCartridge.Parse(Header(flags6: 0x00, flags7: 0x00, byte8: 0, byte10: 0)));

        Assert.Null(mapper.BatteryRam);
    }

    [Fact]
    public void Nes20_Nvram_Only_Cart_Gets_Ram_And_Battery_Ram()
    {
        // Byte 10 high nibble 7: NVRAM 64 << 7 = 8 KiB; no volatile PRG-RAM.
        var mapper = NesMapperFactory.Create(NesCartridge.Parse(Header(flags6: 0x02, flags7: 0x08, byte8: 0, byte10: 0x70)));

        Assert.NotNull(mapper.BatteryRam);
        Assert.Equal(K8, mapper.BatteryRam!.Length);
        mapper.CpuWrite(0x6000, 0x99);
        Assert.Equal(0x99, Read(mapper, 0x6000));
        Assert.True(mapper.BatteryDirty);
    }

    [Fact]
    public void Nes20_Volatile_Ram_Only_Has_Ram_But_No_Battery_Ram()
    {
        // Byte 10 low nibble 7: PRG-RAM 8 KiB; NVRAM 0, so the battery bit alone does not make a battery.
        var mapper = NesMapperFactory.Create(NesCartridge.Parse(Header(flags6: 0x02, flags7: 0x08, byte8: 0, byte10: 0x07)));

        Assert.Null(mapper.BatteryRam);
        mapper.CpuWrite(0x6000, 0x44);
        Assert.Equal(0x44, Read(mapper, 0x6000));
        Assert.False(mapper.BatteryDirty);
    }

    [Fact]
    public void Nes20_Battery_Ram_Is_Exactly_The_Nvram_And_Writes_To_It_Set_Dirty()
    {
        // Byte 10 = 0x87: PRG-RAM 64 << 7 = 8 KiB, NVRAM 64 << 8 = 16 KiB. The window reaches the NVRAM, the battery covers only it.
        var mapper = NesMapperFactory.Create(NesCartridge.Parse(Header(flags6: 0x02, flags7: 0x08, byte8: 0, byte10: 0x87)));

        Assert.NotNull(mapper.BatteryRam);
        Assert.Equal(2 * K8, mapper.BatteryRam!.Length);
        Assert.False(mapper.BatteryDirty);

        mapper.CpuWrite(0x6001, 0x5A);
        Assert.True(mapper.BatteryDirty);
        Assert.Equal(0x5A, mapper.BatteryRam[1]);
        Assert.Equal(0x5A, Read(mapper, 0x6001));
    }

    private static byte Read(INesMapper mapper, ushort address)
    {
        mapper.CpuRead(address, out byte value);
        return value;
    }

    private static NesCartridge Image(int id, int prgRam, int prgNvram, bool battery) => new(
        id,
        0,
        new byte[K32],
        id == 3 ? new byte[K8] : [],
        prgRam,
        prgNvram,
        id == 3 ? 0 : K8,
        0,
        NesMirroring.Horizontal,
        battery,
        false,
        0,
        0);

    // 16-byte header and 32 KiB PRG-ROM (CHR-RAM); byte 8 and byte 10 are the RAM sizes (iNES 1.0 uses byte 8 only).
    private static byte[] Header(byte flags6, byte flags7, byte byte8, byte byte10)
    {
        var file = new byte[16 + K32];
        "NES\u001A"u8.CopyTo(file);
        file[4] = 2;
        file[6] = flags6;
        file[7] = flags7;
        file[8] = byte8;
        file[10] = byte10;
        return file;
    }
}
