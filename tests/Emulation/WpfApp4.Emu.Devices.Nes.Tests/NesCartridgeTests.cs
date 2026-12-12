using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NesCartridgeTests
{
    // 16-byte iNES / NES 2.0 header. b8..b12 are bytes 8..12.
    private static byte[] Header(byte prg, byte chr, byte flags6 = 0, byte flags7 = 0, byte b8 = 0, byte b9 = 0, byte b10 = 0, byte b11 = 0, byte b12 = 0)
        => [0x4E, 0x45, 0x53, 0x1A, prg, chr, flags6, flags7, b8, b9, b10, b11, b12, 0, 0, 0];

    // Header followed by trainer, PRG and CHR; PRG byte i = (byte)i so offsets are easy to check.
    private static byte[] File(byte[] header, int trainer, int prg, int chr)
    {
        var file = new byte[16 + trainer + prg + chr];
        header.CopyTo(file, 0);
        for (int i = 0; i < prg; i++)
        {
            file[16 + trainer + i] = (byte)i;
        }
        return file;
    }

    private static NesCartridge Cart(byte[] prg, byte[] chr, int prgRam = 0, int chrRam = 0, NesMirroring mirroring = NesMirroring.Horizontal)
        => new(0, 0, prg, chr, prgRam, 0, chrRam, 0, mirroring, false, false, 0, 0);

    [Fact]
    public void Parse_Ines_16K_Prg_8K_Chr_Vertical()
    {
        var file = File(Header(1, 1, flags6: 0x01), 0, 16384, 8192);

        var cart = NesCartridge.Parse(file);

        Assert.Equal(0, cart.Mapper);
        Assert.Equal(16384, cart.PrgRom.Length);
        Assert.Equal(8192, cart.ChrRom.Length);
        Assert.Equal(NesMirroring.Vertical, cart.Mirroring);
        Assert.False(cart.IsNes20);
    }

    [Fact]
    public void Parse_Nes20_Reads_Submapper_And_Ram_Sizes()
    {
        // flags7 bits 2-3 = 2 -> NES 2.0; byte 8 high nibble = submapper 3;
        // byte 10: low nibble 7 -> PRG-RAM 64 << 7 = 8192, high nibble 5 -> PRG-NVRAM 64 << 5 = 2048
        var file = File(Header(1, 1, flags7: 0x08, b8: 0x30, b10: 0x57), 0, 16384, 8192);

        var cart = NesCartridge.Parse(file);

        Assert.True(cart.IsNes20);
        Assert.Equal(3, cart.Submapper);
        Assert.Equal(8192, cart.PrgRamSize);
        Assert.Equal(2048, cart.PrgNvramSize);
    }

    [Fact]
    public void Parse_Nes20_Exponent_Prg_Size_Is_2_Pow_E_Times_Multiplier()
    {
        // byte 9 low nibble = 0xF -> exponent notation; byte 4 = E << 2 | (M - 1) / 2 with E = 15, M = 3
        var file = File(Header(0x3D, 0, flags7: 0x08, b9: 0x0F), 0, 98304, 0);

        var cart = NesCartridge.Parse(file);

        Assert.Equal(98304, cart.PrgRom.Length);
    }

    [Fact]
    public void Parse_Trainer_Is_Skipped_512_Bytes()
    {
        var file = new byte[16 + 512 + 16384];
        Header(1, 0, flags6: 0x04).CopyTo(file, 0);
        Array.Fill(file, (byte)0xEE, 16, 512);
        file[16 + 512] = 0xAB;

        var cart = NesCartridge.Parse(file);

        Assert.Equal(0xAB, cart.PrgRom[0]);
        Assert.Equal(16384, cart.PrgRom.Length);
    }

    [Fact]
    public void Parse_DiskDude_Junk_In_Bytes_12_15_Is_Ignored_For_Ines1()
    {
        var header = Header(1, 1);
        header[12] = 0x44; // 'D'
        header[13] = 0x69; // 'i'
        header[14] = 0x73; // 's'
        header[15] = 0x6B; // 'k'
        var file = File(header, 0, 16384, 8192);

        var cart = NesCartridge.Parse(file);

        Assert.False(cart.IsNes20);
        Assert.Equal(0, cart.Mapper);
        Assert.Equal(0, cart.Submapper);
        Assert.Equal(0, cart.ConsoleType);
    }

    [Fact]
    public void Parse_DiskDude_Flags7_0x44_Does_Not_Set_Mapper_High_Nibble()
    {
        // flags7 = 0x44 is iNES 1.0 (bits 2-3 != 2); bytes 12-15 hold text, so the high nibble of flags7 is junk.
        var header = Header(1, 1, flags7: 0x44);
        header[12] = 0x44;
        header[13] = 0x69;
        header[14] = 0x73;
        header[15] = 0x6B;

        var cart = NesCartridge.Parse(File(header, 0, 16384, 8192));

        Assert.False(cart.IsNes20);
        Assert.Equal(0, cart.Mapper);
    }

    [Fact]
    public void Parse_Ines1_Byte8_Zero_Declares_8K_PrgRam_Readable_At_6000()
    {
        var cart = NesCartridge.Parse(File(Header(1, 1), 0, 16384, 8192));
        var mapper = NesMapperFactory.Create(cart);

        Assert.Equal(8192, cart.PrgRamSize);
        Assert.True(mapper.CpuRead(0x6000, out byte value));
        Assert.Equal(0, value);
    }

    [Fact]
    public void Parse_Nes20_Without_PrgRam_Leaves_6000_As_Open_Bus()
    {
        // NES 2.0 with byte 10 = 0: no PRG-RAM, so $6000 is not driven.
        var cart = NesCartridge.Parse(File(Header(1, 1, flags7: 0x08), 0, 16384, 8192));
        var mapper = NesMapperFactory.Create(cart);

        Assert.Equal(0, cart.PrgRamSize);
        Assert.False(mapper.CpuRead(0x6000, out _));
    }

    [Fact]
    public void Parse_Truncated_Prg_Throws_InvalidDataException()
    {
        var file = File(Header(2, 0), 0, 16384, 0); // header says 32 KiB PRG, file has 16 KiB

        Assert.Throws<InvalidDataException>(() => NesCartridge.Parse(file));
    }

    [Fact]
    public void Parse_Bad_Magic_Throws_InvalidDataException()
    {
        var file = File(Header(1, 0), 0, 16384, 0);
        file[0] = 0x00;

        Assert.Throws<InvalidDataException>(() => NesCartridge.Parse(file));
    }

    [Fact]
    public void Nrom_16K_Mirrors_At_C000()
    {
        var prg = new byte[16384];
        prg[0x1234] = 0x5A;
        var mapper = NesMapperFactory.Create(Cart(prg, new byte[8192]));

        Assert.True(mapper.CpuRead(0x8000 + 0x1234, out var lower));
        Assert.True(mapper.CpuRead(0xC000 + 0x1234, out var upper));
        Assert.Equal(0x5A, lower);
        Assert.Equal(0x5A, upper);
    }

    [Fact]
    public void Nrom_Without_PrgRam_Read_6000_Returns_False()
    {
        var mapper = NesMapperFactory.Create(Cart(new byte[16384], new byte[8192], prgRam: 0));

        Assert.False(mapper.CpuRead(0x6000, out _));
    }

    [Fact]
    public void Nrom_ChrRam_Writable_When_No_ChrRom()
    {
        var mapper = NesMapperFactory.Create(Cart(new byte[16384], Array.Empty<byte>(), chrRam: 8192));

        mapper.PpuWrite(0x0010, 0x77);

        Assert.Equal(0x77, mapper.PpuRead(0x0010));
    }

    [Fact]
    public void Nrom_Nametable_Mirroring_Follows_Header()
    {
        var prg = new byte[16384];
        var horizontal = NesMapperFactory.Create(Cart(prg, new byte[8192], mirroring: NesMirroring.Horizontal));
        var vertical = NesMapperFactory.Create(Cart(prg, new byte[8192], mirroring: NesMirroring.Vertical));

        // Horizontal: NT0 and NT1 share a page, NT2 and NT3 share another.
        horizontal.PpuWrite(0x2000, 0x11);
        Assert.Equal(0x11, horizontal.PpuRead(0x2400));
        Assert.NotEqual(0x11, horizontal.PpuRead(0x2800));

        // Vertical: NT0 and NT2 share a page.
        vertical.PpuWrite(0x2000, 0x22);
        Assert.Equal(0x22, vertical.PpuRead(0x2800));
        Assert.NotEqual(0x22, vertical.PpuRead(0x2400));
    }

    [Fact]
    public void Factory_Unknown_Mapper_Throws_NotSupportedException_With_Number()
    {
        var cart = new NesCartridge(200, 0, new byte[16384], new byte[8192], 0, 0, 0, 0, NesMirroring.Horizontal, false, false, 0, 0);

        var ex = Assert.Throws<NotSupportedException>(() => NesMapperFactory.Create(cart));

        Assert.Contains("200", ex.Message);
    }
}
