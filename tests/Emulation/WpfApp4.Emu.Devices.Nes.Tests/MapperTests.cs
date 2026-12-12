using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>UxROM, CNROM and AxROM (mappers 2, 3, 7) on synthetic images, plus the NROM size checks of the factory.</summary>
public sealed class MapperTests
{
    private const int K16 = 16 * 1024;
    private const int K32 = 32 * 1024;

    // PRG bank n starts with (firstByte + n) and ends with (0x50 + n) in the last byte of the bank, so a read shows the bank.
    private static byte[] Prg(int banks, int bankSize, byte firstByte)
    {
        var prg = new byte[banks * bankSize];
        for (int bank = 0; bank < banks; bank++)
        {
            prg[bank * bankSize] = (byte)(firstByte + bank);
            prg[(bank * bankSize) + bankSize - 1] = (byte)(0x50 + bank);
        }

        return prg;
    }

    // CHR bank n (8 KiB) starts with 0x20 + n.
    private static byte[] Chr(int banks)
    {
        var chr = new byte[banks * 8 * 1024];
        for (int bank = 0; bank < banks; bank++)
        {
            chr[bank * 8 * 1024] = (byte)(0x20 + bank);
        }

        return chr;
    }

    private static NesCartridge Cart(int mapper, int submapper, byte[] prg, byte[] chr, NesMirroring mirroring = NesMirroring.Horizontal)
        => new(mapper, submapper, prg, chr, 0, 0, chr.Length == 0 ? 8 * 1024 : 0, 0, mirroring, false, false, 0, 0);

    private static byte Read(INesMapper mapper, ushort address)
    {
        mapper.CpuRead(address, out byte value);
        return value;
    }

    [Fact]
    public void Uxrom_Switches_Low_16K_And_Fixes_Last_Bank()
    {
        // Submapper 1: no bus conflicts, so the value written is the bank number.
        var mapper = NesMapperFactory.Create(Cart(2, 1, Prg(4, K16, 0x10), []));

        Assert.Equal(0x10, Read(mapper, 0x8000));
        Assert.Equal(0x13, Read(mapper, 0xC000));

        mapper.CpuWrite(0x8000, 2);

        Assert.Equal(0x12, Read(mapper, 0x8000));
        Assert.Equal(0x52, Read(mapper, 0xBFFF)); // last byte of bank 2
        Assert.Equal(0x53, Read(mapper, 0xFFFF)); // $C000-$FFFF stays on the last bank

        mapper.CpuWrite(0xFFFF, 6); // 6 wraps modulo 4 banks to bank 2
        Assert.Equal(0x12, Read(mapper, 0x8000));
    }

    [Fact]
    public void Uxrom_Bus_Conflict_Ands_Value_With_Rom_Byte()
    {
        // The ROM byte at $8000 is 0x10 (bank 0). Submapper 2 has bus conflicts: 0x03 & 0x10 = 0, so bank 0 stays selected.
        var conflicting = NesMapperFactory.Create(Cart(2, 2, Prg(4, K16, 0x10), []));
        conflicting.CpuWrite(0x8000, 0x03);
        Assert.Equal(0x10, Read(conflicting, 0x8000));

        // Submapper 1 (no conflicts) and 0 (unspecified, permissive): bank 3 is selected.
        var none = NesMapperFactory.Create(Cart(2, 1, Prg(4, K16, 0x10), []));
        none.CpuWrite(0x8000, 0x03);
        Assert.Equal(0x13, Read(none, 0x8000));

        var unspecified = NesMapperFactory.Create(Cart(2, 0, Prg(4, K16, 0x10), []));
        unspecified.CpuWrite(0x8000, 0x03);
        Assert.Equal(0x13, Read(unspecified, 0x8000));
    }

    [Fact]
    public void Uxrom_Bus_Conflict_Uses_Byte_Of_Currently_Mapped_Bank()
    {
        // Bank bytes at offset 0x20 (0x10 + bank) so the conflict bytes can be placed without changing bank markers.
        var prg = new byte[4 * K16];
        Array.Fill(prg, (byte)0xFF);
        for (int bank = 0; bank < 4; bank++)
        {
            prg[(bank * K16) + 0x20] = (byte)(0x10 + bank);
        }

        prg[(2 * K16) + 0x10] = 0x01; // bank 2, offset 0x10
        prg[(3 * K16) + 0x05] = 0x00; // the fixed last bank, offset 5
        var mapper = NesMapperFactory.Create(Cart(2, 2, prg, []));

        // $8000 reads 0xFF (bank 0): 0x02 & 0xFF = 2, bank 2 is selected.
        mapper.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x12, Read(mapper, 0x8020));

        // The write at $8010 ANDs with bank 2's byte 0x01 (the mapped bank, not bank 0's 0xFF): 0x03 & 0x01 = 1, bank 1.
        mapper.CpuWrite(0x8010, 0x03);
        Assert.Equal(0x11, Read(mapper, 0x8020));

        // A write at $C005 ANDs with the fixed last bank's byte 0x00: 0x02 & 0 = 0, bank 0 (bank 1's 0xFF would give 2).
        mapper.CpuWrite(0xC005, 0x02);
        Assert.Equal(0x10, Read(mapper, 0x8020));
    }

    [Fact]
    public void Uxrom_Has_Chr_Ram_When_No_Chr_Rom()
    {
        var mapper = NesMapperFactory.Create(Cart(2, 1, Prg(2, K16, 0x10), []));

        mapper.PpuWrite(0x0042, 0x77);
        mapper.CpuWrite(0x8000, 1);

        Assert.Equal(0x77, mapper.PpuRead(0x0042));
    }

    [Fact]
    public void Cnrom_Switches_8K_Chr_Bank()
    {
        // Submapper 1: no bus conflicts. CHR has 4 banks, so bits 0-1 select the bank.
        var mapper = NesMapperFactory.Create(Cart(3, 1, Prg(2, K16, 0x10), Chr(4)));

        Assert.Equal(0x20, mapper.PpuRead(0x0000));

        mapper.CpuWrite(0x8000, 2);
        Assert.Equal(0x22, mapper.PpuRead(0x0000));

        mapper.CpuWrite(0x8000, 0xFD); // bits 0-1 = 01
        Assert.Equal(0x21, mapper.PpuRead(0x0000));

        // No PRG banking: $8000 still shows the first PRG bank.
        Assert.Equal(0x10, Read(mapper, 0x8000));
    }

    [Fact]
    public void Cnrom_Bus_Conflict_Ands_Value_With_Rom_Byte()
    {
        // The ROM byte at $8000 is 0x10. Submapper 2 has conflicts: 0x02 & 0x10 = 0, so CHR bank 0 stays.
        var conflicting = NesMapperFactory.Create(Cart(3, 2, Prg(2, K16, 0x10), Chr(4)));
        conflicting.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x20, conflicting.PpuRead(0x0000));

        // Submapper 1 (no conflicts) and 0 (unspecified, permissive): CHR bank 2 is selected.
        var none = NesMapperFactory.Create(Cart(3, 1, Prg(2, K16, 0x10), Chr(4)));
        none.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x22, none.PpuRead(0x0000));

        var unspecified = NesMapperFactory.Create(Cart(3, 0, Prg(2, K16, 0x10), Chr(4)));
        unspecified.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x22, unspecified.PpuRead(0x0000));
    }

    [Fact]
    public void Cnrom_Keeps_Header_Mirroring()
    {
        var mapper = NesMapperFactory.Create(Cart(3, 1, Prg(1, K16, 0x10), Chr(1), NesMirroring.Vertical));

        mapper.PpuWrite(0x2000, 0x33);

        Assert.Equal(0x33, mapper.PpuRead(0x2800));
        Assert.NotEqual(0x33, mapper.PpuRead(0x2400));
    }

    [Fact]
    public void Axrom_Switches_32K_Prg_And_Single_Screen_Mirroring()
    {
        var mapper = NesMapperFactory.Create(Cart(7, 1, Prg(4, K32, 0x40), []));

        Assert.Equal(0x40, Read(mapper, 0x8000));
        Assert.Equal(0x50, Read(mapper, 0xFFFF));

        // Bits 0-2 select the 32 KiB bank; bit 4 clear = single screen, low page.
        mapper.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x42, Read(mapper, 0x8000));
        Assert.Equal(0x52, Read(mapper, 0xFFFF));

        mapper.PpuWrite(0x2000, 0x11);
        Assert.Equal(0x11, mapper.PpuRead(0x2400));
        Assert.Equal(0x11, mapper.PpuRead(0x2800));
        Assert.Equal(0x11, mapper.PpuRead(0x2C00));

        // Bit 4 set = high page; bits 0-2 = 5 wrap modulo 4 banks to bank 1.
        mapper.CpuWrite(0x8000, 0x15);
        Assert.Equal(0x41, Read(mapper, 0x8000));
        Assert.Equal(0x00, mapper.PpuRead(0x2000)); // the high page is untouched so far
        mapper.PpuWrite(0x2000, 0x22);
        Assert.Equal(0x22, mapper.PpuRead(0x2C00));

        // Back to the low page: the first write is still there.
        mapper.CpuWrite(0x8000, 0x02);
        Assert.Equal(0x11, mapper.PpuRead(0x2000));
    }

    [Fact]
    public void Axrom_Bus_Conflict_Only_With_Submapper_2()
    {
        // The ROM byte at $8000 is 0x40. Submapper 2: 0x01 & 0x40 = 0 keeps bank 0. Submapper 1 and 0: bank 1 is selected.
        var conflicting = NesMapperFactory.Create(Cart(7, 2, Prg(2, K32, 0x40), []));
        conflicting.CpuWrite(0x8000, 0x01);
        Assert.Equal(0x40, Read(conflicting, 0x8000));

        var none = NesMapperFactory.Create(Cart(7, 1, Prg(2, K32, 0x40), []));
        none.CpuWrite(0x8000, 0x01);
        Assert.Equal(0x41, Read(none, 0x8000));

        var unspecified = NesMapperFactory.Create(Cart(7, 0, Prg(2, K32, 0x40), []));
        unspecified.CpuWrite(0x8000, 0x01);
        Assert.Equal(0x41, Read(unspecified, 0x8000));
    }

    [Fact]
    public void Axrom_Has_Chr_Ram()
    {
        var mapper = NesMapperFactory.Create(Cart(7, 1, Prg(1, K32, 0x40), []));

        mapper.PpuWrite(0x0123, 0x99);
        mapper.CpuWrite(0x8000, 0x11); // a bank switch does not touch CHR-RAM

        Assert.Equal(0x99, mapper.PpuRead(0x0123));
    }

    [Fact]
    public void Cnrom_PrgRam_Is_Present_Only_When_Header_Declares_It()
    {
        var declared = new NesCartridge(3, 1, Prg(1, K16, 0x10), Chr(1), 8 * 1024, 0, 0, 0, NesMirroring.Horizontal, false, false, 0, 0);
        var undeclared = Cart(3, 1, Prg(1, K16, 0x10), Chr(1));

        var withRam = NesMapperFactory.Create(declared);
        withRam.CpuWrite(0x6000, 0x5A);
        Assert.True(withRam.CpuRead(0x6000, out byte stored));
        Assert.Equal(0x5A, stored);

        var openBus = NesMapperFactory.Create(undeclared);
        Assert.False(openBus.CpuRead(0x6000, out _));
    }

    [Fact]
    public void Factory_Creates_Mappers_2_3_7()
    {
        Assert.NotNull(NesMapperFactory.Create(Cart(2, 0, Prg(2, K16, 0x10), [])));
        Assert.NotNull(NesMapperFactory.Create(Cart(3, 0, Prg(1, K16, 0x10), Chr(1))));
        Assert.NotNull(NesMapperFactory.Create(Cart(7, 0, Prg(1, K32, 0x40), [])));
    }

    [Fact]
    public void Nrom_Rejects_Prg_Size_Other_Than_16_Or_32_K()
    {
        var cart = Cart(0, 0, new byte[8 * 1024], new byte[8 * 1024]);

        Assert.Throws<InvalidDataException>(() => NesMapperFactory.Create(cart));
    }

    [Fact]
    public void Nrom_Rejects_Chr_Size_Other_Than_0_Or_8_K()
    {
        var cart = Cart(0, 0, new byte[K16], new byte[4 * 1024]);

        Assert.Throws<InvalidDataException>(() => NesMapperFactory.Create(cart));
    }
}
