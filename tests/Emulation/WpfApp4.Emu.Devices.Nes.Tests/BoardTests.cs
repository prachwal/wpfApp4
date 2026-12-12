using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// The banked boards of docs/emulation/nes/plans/cartridges on synthetic images: every 8 KiB PRG bank starts with its own number
/// and every 1 KiB CHR bank does too, so a read shows which bank is mapped.
/// </summary>
#pragma warning disable CA1861 // expected banks read best inline
public sealed class BoardTests
{
    private static INesMapper Board(int mapper, int prgKb = 128, int chrKb = 128, int submapper = 0, int ramKb = 8, bool battery = false)
    {
        var prg = new byte[prgKb * 1024];
        for (int i = 0; i < prg.Length; i += 0x2000)
        {
            prg[i] = (byte)(i / 0x2000);
        }

        var chr = new byte[chrKb * 1024];
        for (int i = 0; i < chr.Length; i += 0x400)
        {
            chr[i] = (byte)(i / 0x400);
        }

        return NesMapperFactory.Create(new NesCartridge(mapper, submapper, prg, chr, ramKb * 1024, 0, chrKb == 0 ? 8 * 1024 : 0, 0,
            NesMirroring.Vertical, battery, false, 0, 0));
    }

    private static int Cpu(INesMapper m, int address) => m.CpuRead((ushort)address, out byte v) ? v : -1;

    private static void Write(INesMapper m, int address, int value) => m.CpuWrite((ushort)address, (byte)value);

    private static int Ppu(INesMapper m, int address) => m.PpuRead((ushort)address);

    private static void Clock(INesMapper m, int cycles)
    {
        for (int i = 0; i < cycles; i++)
        {
            m.CpuClock();
        }
    }

    // ---- MMC1 ----

    private static void Mmc1(INesMapper m, int address, int value)
    {
        for (int bit = 0; bit < 5; bit++)
        {
            Write(m, address, (value >> bit) & 1);
            Clock(m, 2);
        }
    }

    [Fact]
    public void Mmc1_Power_On_Fixes_Last_Bank_And_Switches_The_First()
    {
        var m = Board(1);
        Assert.Equal(14, Cpu(m, 0xC000));
        Mmc1(m, 0xE000, 3);
        Assert.Equal(6, Cpu(m, 0x8000));
        Assert.Equal(14, Cpu(m, 0xC000));
    }

    [Fact]
    public void Mmc1_Bit7_Resets_The_Shift_Register()
    {
        var m = Board(1);
        for (int i = 0; i < 3; i++)
        {
            Write(m, 0xE000, 1);
            Clock(m, 2);
        }

        Write(m, 0x8000, 0x80);
        Clock(m, 2);
        Mmc1(m, 0xE000, 2);
        Assert.Equal(4, Cpu(m, 0x8000));
    }

    [Fact]
    public void Mmc1_Ignores_A_Write_On_The_Next_Cycle()
    {
        var m = Board(1);
        Write(m, 0x8000, 0x80);
        Clock(m, 2);
        Write(m, 0xE000, 1);
        Clock(m, 1);
        Write(m, 0xE000, 1); // RMW second write: dropped
        Clock(m, 2);
        for (int i = 0; i < 4; i++)
        {
            Write(m, 0xE000, 0);
            Clock(m, 2);
        }

        Assert.Equal(2, Cpu(m, 0x8000)); // bank 1, not 3
    }

    [Fact]
    public void Mmc1_Chr_Modes_Mirroring_And_Ram_Disable()
    {
        var m = Board(1);
        Mmc1(m, 0x8000, 0x1F); // PRG mode 3, CHR 4K, horizontal
        Mmc1(m, 0xA000, 5);
        Mmc1(m, 0xC000, 9);
        Assert.Equal(20, Ppu(m, 0x0000));
        Assert.Equal(36, Ppu(m, 0x1000));
        m.PpuWrite(0x2000, 7);
        Assert.Equal(7, Ppu(m, 0x2400));
        Write(m, 0x6000, 9);
        Assert.Equal(9, Cpu(m, 0x6000));
        Mmc1(m, 0xE000, 0x10);
        Assert.Equal(-1, Cpu(m, 0x6000));
    }

    [Fact]
    public void Mmc1_Surom_Chr_Bit4_Selects_The_256K_Half()
    {
        var m = Board(1, prgKb: 512, chrKb: 0);
        Mmc1(m, 0xA000, 0x10);
        Assert.Equal(32, Cpu(m, 0x8000));
        Assert.Equal(62, Cpu(m, 0xC000));
    }

    // ---- MMC3 ----

    private static void Mmc3Bank(INesMapper m, int register, int value)
    {
        Write(m, 0x8000, register);
        Write(m, 0x8001, value);
    }

    [Fact]
    public void Mmc3_Prg_Modes_And_Chr_Inversion()
    {
        var m = Board(4);
        Mmc3Bank(m, 6, 3);
        Mmc3Bank(m, 7, 4);
        Mmc3Bank(m, 0, 9);
        Mmc3Bank(m, 2, 20);
        Assert.Equal(new[] { 3, 4, 14, 15 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000), Cpu(m, 0xC000), Cpu(m, 0xE000) });
        Assert.Equal(new[] { 8, 9, 20 }, new[] { Ppu(m, 0x0000), Ppu(m, 0x0400), Ppu(m, 0x1000) });
        Write(m, 0x8000, 0xC0);
        Assert.Equal(14, Cpu(m, 0x8000));
        Assert.Equal(3, Cpu(m, 0xC000));
        Assert.Equal(20, Ppu(m, 0x0000));
        Assert.Equal(8, Ppu(m, 0x1000));
    }

    private static void A12Rise(INesMapper m, int lowCycles = 4)
    {
        m.PpuAddressChanged(0x0000);
        Clock(m, lowCycles);
        m.PpuAddressChanged(0x1000);
    }

    [Fact]
    public void Mmc3_Irq_Fires_After_Latch_Plus_One_Clocks_And_Short_Pulses_Are_Filtered()
    {
        var m = Board(4);
        Write(m, 0xC000, 2);
        Write(m, 0xC001, 0);
        Write(m, 0xE001, 0);
        A12Rise(m);
        A12Rise(m);
        A12Rise(m, lowCycles: 1);
        Assert.False(m.IrqLine);
        A12Rise(m);
        Assert.True(m.IrqLine);
        Write(m, 0xE000, 0);
        Assert.False(m.IrqLine);
    }

    [Fact]
    public void Mmc3_Revision_B_With_Latch_Zero_Fires_Every_Clock()
    {
        var m = Board(4);
        Write(m, 0xC000, 0);
        Write(m, 0xE001, 0);
        A12Rise(m);
        Assert.True(m.IrqLine);
        Write(m, 0xE000, 0);
        Write(m, 0xE001, 0);
        A12Rise(m);
        Assert.True(m.IrqLine);
    }

    // ---- Color Dreams, BNROM, NINA-001, Action 53 ----

    [Fact]
    public void ColorDreams_Selects_Prg_And_Chr_With_Bus_Conflicts()
    {
        var m = Board(11);
        // The ROM byte at $8000 is the bank number 0; $8001 is 0 too, so write where the ROM holds $FF.
        var prg = new byte[128 * 1024];
        Array.Fill(prg, (byte)0xFF);
        for (int i = 0; i < prg.Length; i += 0x8000)
        {
            prg[i] = (byte)(i / 0x8000);
        }

        var chr = new byte[128 * 1024];
        chr[3 * 0x2000] = 0x33;
        m = NesMapperFactory.Create(new NesCartridge(11, 0, prg, chr, 0, 0, 0, 0, NesMirroring.Horizontal, false, false, 0, 0));
        Write(m, 0x8001, 0x32);
        Assert.Equal(2, Cpu(m, 0x8000));
        Assert.Equal(0x33, Ppu(m, 0x0000));
    }

    [Fact]
    public void Bnrom_And_Nina_Are_Told_Apart_By_Chr_Size()
    {
        var bnrom = Board(34, chrKb: 0);
        Write(bnrom, 0x8004, 3); // ROM byte 0 there: the conflict keeps bank 0
        Assert.Equal(0, Cpu(bnrom, 0x8000));

        var nina = Board(34, chrKb: 64);
        Write(nina, 0x7FFD, 1);
        Write(nina, 0x7FFE, 3);
        Write(nina, 0x7FFF, 5);
        Assert.Equal(4, Cpu(nina, 0x8000));
        Assert.Equal(12, Ppu(nina, 0x0000));
        Assert.Equal(20, Ppu(nina, 0x1000));
        Assert.Equal(3, Cpu(nina, 0x7FFE)); // the registers are RAM too
    }

    [Fact]
    public void Action53_Power_On_And_Unrom_Style_256K()
    {
        var m = Board(28, prgKb: 512, chrKb: 0);
        Assert.Equal(63, Cpu(m, 0xE000));
        Write(m, 0x5000, 0x81);
        Write(m, 0x8000, 7); // outer: the last 32 KiB of the first 256 KiB game
        Write(m, 0x5000, 0x80);
        Write(m, 0x8000, 0x3C); // 256K, fixed $C000
        Write(m, 0x5000, 0x01);
        Write(m, 0x8000, 3);
        Assert.Equal(6, Cpu(m, 0x8000));
        Assert.Equal(30, Cpu(m, 0xC000));
    }

    // ---- MMC2 / MMC4 ----

    [Fact]
    public void Mmc2_Latch_Flips_After_The_Triggering_Read_And_Peek_Leaves_It()
    {
        var m = Board(9);
        Write(m, 0xB000, 1);
        Write(m, 0xC000, 2);
        Assert.Equal(8, Ppu(m, 0x0000)); // latch starts at $FE
        m.PpuPeek(0x0FD8);
        Assert.Equal(8, Ppu(m, 0x0000));
        Ppu(m, 0x0FD9); // MMC2 left latch needs the exact address
        Assert.Equal(8, Ppu(m, 0x0000));
        Ppu(m, 0x0FD8);
        Assert.Equal(4, Ppu(m, 0x0000));
        Write(m, 0xA000, 3);
        Assert.Equal(new[] { 3, 13, 14, 15 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000), Cpu(m, 0xC000), Cpu(m, 0xE000) });
    }

    [Fact]
    public void Mmc4_Switches_16K_And_Its_Left_Latch_Uses_A_Range()
    {
        var m = Board(10);
        Write(m, 0xB000, 1);
        Write(m, 0xC000, 2);
        Ppu(m, 0x0FDA);
        Assert.Equal(4, Ppu(m, 0x0000));
        Write(m, 0xA000, 2);
        Assert.Equal(4, Cpu(m, 0x8000));
        Assert.Equal(14, Cpu(m, 0xC000));
    }

    // ---- VRC2 / VRC4 ----

    [Fact]
    public void Vrc2a_Swaps_A0_A1_And_Drops_The_Low_Chr_Bit()
    {
        var m = Board(22);
        Write(m, 0x8000, 3);
        Write(m, 0xB000, 0x0A); // CHR0 low
        Write(m, 0xB002, 0x01); // CHR0 high on VRC2a
        Assert.Equal(3, Cpu(m, 0x8000));
        Assert.Equal(0x1A >> 1, Ppu(m, 0x0000));
    }

    [Theory]
    [InlineData(21, 1, 0x02, 0x04)]
    [InlineData(21, 2, 0x40, 0x80)]
    [InlineData(23, 1, 0x01, 0x02)]
    [InlineData(23, 2, 0x04, 0x08)]
    [InlineData(25, 1, 0x02, 0x01)]
    [InlineData(25, 2, 0x08, 0x04)]
    public void Vrc4_Wiring_Follows_The_Submapper(int mapper, int submapper, int a0, int a1)
    {
        foreach (int sub in new[] { submapper, 0 })
        {
            var m = Board(mapper, submapper: sub);
            Write(m, 0xB000 | a1, 5); // register 2: CHR1 low
            Write(m, 0xB000 | a0 | a1, 1); // register 3: CHR1 high
            Assert.Equal(0x15, Ppu(m, 0x0400));
            Write(m, 0x9000 | a1, 2); // PRG swap
            Assert.Equal(14, Cpu(m, 0x8000));
        }
    }

    [Fact]
    public void Vrc4_Irq_Counts_Cycles_And_Scanlines()
    {
        var m = Board(23, submapper: 1);
        Write(m, 0xF000, 0x0E);
        Write(m, 0xF001, 0x0F); // latch $FE
        Write(m, 0xF002, 0x06); // enable, cycle mode
        Clock(m, 1);
        Assert.False(m.IrqLine);
        Clock(m, 1);
        Assert.True(m.IrqLine);
        Write(m, 0xF003, 0);
        Assert.False(m.IrqLine);
        Write(m, 0xF000, 0x0F);
        Write(m, 0xF002, 0x02); // scanline mode: one count per 341/3 cycles
        Clock(m, 113);
        Assert.False(m.IrqLine);
        Clock(m, 1);
        Assert.True(m.IrqLine);
    }

    // ---- VRC6 / VRC7 ----

    [Fact]
    public void Vrc6_Banks_And_Swapped_Lines_On_26()
    {
        var m = Board(24);
        Write(m, 0x8000, 2);
        Write(m, 0xC000, 5);
        Write(m, 0xD001, 9);
        Assert.Equal(new[] { 4, 5, 5, 15 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000), Cpu(m, 0xC000), Cpu(m, 0xE000) });
        Assert.Equal(9, Ppu(m, 0x0400));
        var swapped = Board(26);
        Write(swapped, 0xD002, 9); // A1 is A0 here
        Assert.Equal(9, Ppu(swapped, 0x0400));
    }

    [Fact]
    public void Vrc6_Saw_Accumulates_Over_Seven_Steps()
    {
        var m = Board(24);
        Write(m, 0xB000, 8);
        Write(m, 0xB001, 0);
        Write(m, 0xB002, 0x80);
        float peak = 0;
        for (int i = 0; i < 14; i++)
        {
            Clock(m, 1);
            peak = Math.Max(peak, m.ExpansionAudio());
        }

        Assert.True(peak > 0);
    }

    [Theory]
    [InlineData(1, 0x8008)]
    [InlineData(2, 0x8010)]
    [InlineData(0, 0x8010)]
    [InlineData(0, 0x8008)]
    public void Vrc7_Second_Prg_Register_Follows_The_Wiring(int submapper, int address)
    {
        var m = Board(85, submapper: submapper);
        Write(m, 0x8000, 1);
        Write(m, address, 2);
        Write(m, 0x9000, 3);
        Write(m, 0x9010, 7); // FM register select, not a bank
        Write(m, 0xA000, 6);
        Assert.Equal(new[] { 1, 2, 3, 15 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000), Cpu(m, 0xC000), Cpu(m, 0xE000) });
        Assert.Equal(6, Ppu(m, 0x0000));
    }

    // ---- FME-7 ----

    private static void Fme7(INesMapper m, int command, int value)
    {
        Write(m, 0x8000, command);
        Write(m, 0xA000, value);
    }

    [Fact]
    public void Fme7_Banks_6000_Rom_Or_Ram_And_Irq_Underflow()
    {
        var m = Board(69);
        Fme7(m, 8, 5);
        Assert.Equal(5, Cpu(m, 0x6000));
        Fme7(m, 8, 0xC0);
        Write(m, 0x6000, 0x42);
        Assert.Equal(0x42, Cpu(m, 0x6000));
        Fme7(m, 8, 0x40);
        Assert.Equal(-1, Cpu(m, 0x6000));
        Fme7(m, 9, 7);
        Fme7(m, 3, 100);
        Assert.Equal(7, Cpu(m, 0x8000));
        Assert.Equal(100, Ppu(m, 0x0C00));
        Fme7(m, 0x0E, 2);
        Fme7(m, 0x0F, 0);
        Fme7(m, 0x0D, 0x81);
        Clock(m, 2);
        Assert.False(m.IrqLine);
        Clock(m, 1);
        Assert.True(m.IrqLine);
        Fme7(m, 0x0D, 0);
        Assert.False(m.IrqLine);
    }

    // ---- Namco 163 ----

    [Fact]
    public void Namco163_Banks_Nametables_Ram_And_Irq()
    {
        var m = Board(19, battery: true);
        Write(m, 0x8000, 9);
        Write(m, 0xE000, 2);
        Assert.Equal(9, Ppu(m, 0x0000));
        Assert.Equal(2, Cpu(m, 0x8000));
        Write(m, 0xC000, 4); // nametable 0 from CHR ROM
        Assert.Equal(4, Ppu(m, 0x2000));
        Write(m, 0xF800, 0x80 | 0x10);
        Write(m, 0x4800, 0x11);
        Write(m, 0x4800, 0x22);
        Write(m, 0xF800, 0x80 | 0x10);
        Assert.Equal(0x11, Cpu(m, 0x4800));
        Assert.Equal(0x22, Cpu(m, 0x4800));
        Write(m, 0x5000, 0xFD);
        Write(m, 0x5800, 0xFF);
        Clock(m, 1);
        Assert.False(m.IrqLine);
        Clock(m, 5);
        Assert.True(m.IrqLine);
        Assert.Equal(0xFF, Cpu(m, 0x5000));
        Assert.NotNull(m.BatteryRam);
        Assert.Equal((8 * 1024) + 128, m.BatteryRam!.Length);
    }

    // ---- MMC5 ----

    [Fact]
    public void Mmc5_Prg_Modes_Ram_Protect_And_Multiplier()
    {
        var m = Board(5, ramKb: 64);
        Assert.Equal(15, Cpu(m, 0xE000));
        Write(m, 0x5114, 0x83);
        Write(m, 0x5115, 0x84);
        Write(m, 0x5116, 0x85);
        Assert.Equal(new[] { 3, 4, 5 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000), Cpu(m, 0xC000) });
        Write(m, 0x5100, 1); // two 16K banks
        Assert.Equal(new[] { 4, 5 }, new[] { Cpu(m, 0x8000), Cpu(m, 0xA000) });
        Write(m, 0x6000, 1);
        Assert.Equal(0, Cpu(m, 0x6000));
        Write(m, 0x5102, 2);
        Write(m, 0x5103, 1);
        Write(m, 0x6000, 1);
        Assert.Equal(1, Cpu(m, 0x6000));
        Write(m, 0x5205, 200);
        Write(m, 0x5206, 3);
        Assert.Equal(600 & 0xFF, Cpu(m, 0x5205));
        Assert.Equal(600 >> 8, Cpu(m, 0x5206));
    }

    [Fact]
    public void Mmc5_Chr_Modes_Fill_Nametable_And_Separate_Sets()
    {
        var m = Board(5);
        Write(m, 0x5101, 3);
        Write(m, 0x5120, 7);
        Write(m, 0x5128, 40);
        m.PpuRegisterWrite(0, 0x20); // 8x16 sprites
        m.PpuScanline(0, true);
        Assert.Equal(40, Ppu(m, 0x0000));
        Assert.Equal(7, m.PpuReadSprite(0x0000));
        Write(m, 0x5106, 0x5A);
        Write(m, 0x5107, 2);
        Write(m, 0x5105, 0xFF);
        Assert.Equal(0x5A, Ppu(m, 0x2000));
        Assert.Equal(0xAA, Ppu(m, 0x23C0));
    }

    [Fact]
    public void Mmc5_Scanline_Irq_And_Extended_Attributes()
    {
        var m = Board(5);
        Write(m, 0x5203, 3);
        Write(m, 0x5204, 0x80);
        m.PpuRegisterWrite(1, 0x18);
        for (int line = 0; line < 3; line++)
        {
            m.PpuScanline(line, true);
        }

        Assert.False(m.IrqLine);
        m.PpuScanline(3, true);
        Assert.True(m.IrqLine);
        Assert.Equal(0xC0, Cpu(m, 0x5204));
        Assert.False(m.IrqLine);
        m.PpuScanline(240, true);
        Assert.Equal(0, Cpu(m, 0x5204));

        Write(m, 0x5104, 2);
        Write(m, 0x5C00 + 5, 0x42); // tile 5: 4K bank 2, palette 1
        Write(m, 0x5104, 1);
        Write(m, 0x5101, 1);
        m.PpuScanline(0, true);
        Ppu(m, 0x2005);
        Assert.Equal(0x55, Ppu(m, 0x23C1));
        Assert.Equal(8, Ppu(m, 0x0000));
    }

    // ---- unusual images and state ----

    [Fact]
    public void Nrom368_Maps_4800_To_FFFF_And_Axrom_16K_Is_Mirrored()
    {
        var m = Board(0, prgKb: 48, chrKb: 8);
        Assert.Equal(-1, Cpu(m, 0x4020));
        Assert.Equal(1, Cpu(m, 0x6000)); // PRG offset $2000
        Assert.Equal(5, Cpu(m, 0xE000)); // PRG offset $A000
        var axrom = Board(7, prgKb: 16, chrKb: 0);
        Assert.Equal(Cpu(axrom, 0x8000), Cpu(axrom, 0xC000));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(19)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(69)]
    [InlineData(85)]
    public void State_Round_Trips(int mapper)
    {
        var source = Board(mapper);
        foreach (int address in new[] { 0x5000, 0x5101, 0x5120, 0x8000, 0x8001, 0xA000, 0xB000, 0xD000, 0xE000 })
        {
            Write(source, address, 3);
            Clock(source, 2);
        }

        source.PpuWrite(0x2003, 0x77);
        var target = Board(mapper);
        target.RestoreState(source.CaptureState());

        for (int address = 0x8000; address < 0x10000; address += 0x2000)
        {
            Assert.Equal(Cpu(source, address), Cpu(target, address));
        }

        for (int address = 0; address < 0x2400; address += 0x400)
        {
            Assert.Equal(source.PpuPeek((ushort)address), target.PpuPeek((ushort)address));
        }

        Assert.Equal(source.CaptureState(), target.CaptureState());
        Assert.Throws<ArgumentException>(() => target.RestoreState(new byte[3]));
    }
}
