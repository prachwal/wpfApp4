using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Machines.Apple2e;
using Xunit;

namespace WpfApp4.Emu.Machines.Apple2e.Tests;

public sealed class Apple2eBusTests
{
    private static byte[] CreateTestRom()
    {
        var rom = new byte[Apple2eBus.RomLength];
        // $C100 (offset $0100) internal slot 1 marker
        rom[0x0100] = 0x11;
        // $C300 (offset $0300) internal 80-col ROM marker
        rom[0x0300] = 0x33;
        // $C800 (offset $0800) internal C8 ROM marker
        rom[0x0800] = 0x88;
        // $D000 (offset $1000) Monitor ROM marker
        rom[0x1000] = 0xDD;
        // Reset vector -> $D000
        rom[0x3FFC] = 0x00;
        rom[0x3FFD] = 0xD0;
        // $D000: BRA +2 (65C02 instruction $80 $02), skipped $EA $EA, then LDA #$42 ($A9 $42), STP ($DB)
        rom[0x1000] = 0x80; // BRA
        rom[0x1001] = 0x02;
        rom[0x1002] = 0xEA;
        rom[0x1003] = 0xEA;
        rom[0x1004] = 0xA9; // LDA #$42
        rom[0x1005] = 0x42;
        rom[0x1006] = 0xDB; // STP (65C02)
        return rom;
    }

    [Fact]
    public void CreateUsesCmos65C02AndExecutes65C02Opcodes()
    {
        var app = Apple2eMachine.Create(CreateTestRom());

        Assert.Equal("WDC 65C02", app.Machine.Cpu.Name);

        // Execute BRA +2, LDA #$42, STP
        app.Machine.Run(20, CancellationToken.None);

        var cpu = Assert.IsType<Cpu6502>(app.Machine.Cpu);
        Assert.Equal(0x42u, cpu.Registers[0].Value);
        Assert.True(cpu.Halted);
    }

    [Fact]
    public void RamRdAndRamWrtSwitchBetweenMainAndAux64K()
    {
        var bus = new Apple2eBus(CreateTestRom());

        // Write to Main RAM $0800
        bus.Write(0x0800, 0xAA);
        Assert.Equal(0xAA, bus.PeekMain(0x0800));
        Assert.Equal(0x00, bus.PeekAux(0x0800));

        // Enable RAMWRT ($C005), keep RAMRD off ($C002)
        bus.Write(0xC005, 0x00);
        bus.Write(0x0800, 0xBB);
        Assert.Equal(0xAA, bus.PeekMain(0x0800));
        Assert.Equal(0xBB, bus.PeekAux(0x0800));
        Assert.Equal(0xAA, bus.Read(0x0800));
        Assert.NotEqual(0, bus.Read(0xC014) & 0x80); // RDRAMWRT
        Assert.Equal(0, bus.Read(0xC013) & 0x80);    // RDRAMRD

        // Enable RAMRD ($C003)
        bus.Write(0xC003, 0x00);
        Assert.Equal(0xBB, bus.Read(0x0800));
        Assert.NotEqual(0, bus.Read(0xC013) & 0x80);

        // Disable RAMRD ($C002) and RAMWRT ($C004)
        bus.Write(0xC002, 0x00);
        bus.Write(0xC004, 0x00);
        Assert.Equal(0xAA, bus.Read(0x0800));
    }

    [Fact]
    public void EightyStoreAndPage2RouteTextPage1AndHiResPage1ToAux()
    {
        var bus = new Apple2eBus(CreateTestRom());

        bus.Write(0x0400, 0x4D); // 'M' in Main text page 1
        bus.Write(0x2000, 0x11); // Main Hi-Res page 1

        // Enable 80STORE ($C001) + PAGE2 ($C055) -> $0400-$07FF maps to Aux
        bus.Write(0xC001, 0x00);
        bus.Write(0xC055, 0x00);
        bus.Write(0x0400, 0x41); // 'A' in Aux text page 1

        Assert.Equal(0x4D, bus.PeekMain(0x0400));
        Assert.Equal(0x41, bus.PeekAux(0x0400));
        Assert.Equal(0x41, bus.Read(0x0400));

        // With HIRES off, $2000 still goes to Main even with 80STORE + PAGE2
        Assert.Equal(0x11, bus.Read(0x2000));

        // Enable HIRES ($C057) -> $2000-$3FFF maps to Aux
        bus.Write(0xC057, 0x00);
        bus.Write(0x2000, 0x22);
        Assert.Equal(0x11, bus.PeekMain(0x2000));
        Assert.Equal(0x22, bus.PeekAux(0x2000));
        Assert.Equal(0x22, bus.Read(0x2000));
    }

    [Fact]
    public void AltZpSwitchesZeroPageStackAndLanguageCardBankToAux()
    {
        var bus = new Apple2eBus(CreateTestRom());

        bus.Write(0x0010, 0x11);
        bus.Write(0x0120, 0x22);

        // Enable ALTZP ($C009)
        bus.Write(0xC009, 0x00);
        bus.Write(0x0010, 0x33);
        bus.Write(0x0120, 0x44);

        Assert.Equal(0x11, bus.PeekMain(0x0010));
        Assert.Equal(0x22, bus.PeekMain(0x0120));
        Assert.Equal(0x33, bus.PeekAux(0x0010));
        Assert.Equal(0x44, bus.PeekAux(0x0120));
        Assert.NotEqual(0, bus.Read(0xC016) & 0x80); // RDALTZP

        // Disable ALTZP ($C008)
        bus.Write(0xC008, 0x00);
        Assert.Equal(0x11, bus.Read(0x0010));
        Assert.Equal(0x22, bus.Read(0x0120));
    }

    [Fact]
    public void LanguageCardSwitchesBankAndWriteEnable()
    {
        var bus = new Apple2eBus(CreateTestRom());

        // Read $D000 initially -> ROM ($80 = BRA)
        Assert.Equal(0x80, bus.Read(0xD000));

        // $C083 read twice enables LC RAM read + write (Bank 2)
        _ = bus.Read(0xC083);
        _ = bus.Read(0xC083);
        bus.Write(0xD000, 0x5A);
        Assert.Equal(0x5A, bus.Read(0xD000));
        Assert.NotEqual(0, bus.Read(0xC012) & 0x80); // RDLCRAM
        Assert.NotEqual(0, bus.Read(0xC011) & 0x80); // RDBANK2

        // Switch to Bank 1 ($C08B read twice) -> $D000 should be different (0x00)
        _ = bus.Read(0xC08B);
        _ = bus.Read(0xC08B);
        Assert.Equal(0x00, bus.Read(0xD000));
        Assert.Equal(0, bus.Read(0xC011) & 0x80); // Bank 1
    }

    [Fact]
    public void InternalCxRomAndSlotC3RomControlSlotAndInternalRomMapping()
    {
        var bus = new Apple2eBus(CreateTestRom());
        var dummyCard = new Apple2MemoryExpansionCard();
        bus.Expansions.Insert(1, dummyCard);

        // Default: INTCXROM = false -> $C300 is internal ($33 because SLOTC3ROM = false)
        Assert.Equal(0x33, bus.Read(0xC300));
        Assert.Equal(0, bus.Read(0xC015) & 0x80); // INTCXROM off
        Assert.Equal(0, bus.Read(0xC017) & 0x80); // SLOTC3ROM off

        // Enable INTCXROM ($C007) -> $C100 reads internal ROM ($11)
        bus.Write(0xC007, 0x00);
        Assert.Equal(0x11, bus.Read(0xC100));
        Assert.NotEqual(0, bus.Read(0xC015) & 0x80);

        // Disable INTCXROM ($C006)
        bus.Write(0xC006, 0x00);
        Assert.Equal(0, bus.Read(0xC015) & 0x80);
    }

    [Fact]
    public void VideoSoftSwitchesUpdateEightyColumnsAltCharSetAndDoubleHiRes()
    {
        var bus = new Apple2eBus(CreateTestRom());

        bus.Write(0xC00D, 0x00); // 80COL on
        bus.Write(0xC00F, 0x00); // ALTCHARSET on
        bus.Write(0xC05E, 0x00); // DHIRES on (AN3 clear)

        Assert.True(bus.EightyColumns);
        Assert.True(bus.AltCharSet);
        Assert.True(bus.DoubleHiRes);
        Assert.NotEqual(0, bus.Read(0xC01F) & 0x80);
        Assert.NotEqual(0, bus.Read(0xC01E) & 0x80);

        bus.Write(0xC00C, 0x00); // 80COL off
        bus.Write(0xC00E, 0x00); // ALTCHARSET off
        bus.Write(0xC05F, 0x00); // DHIRES off

        Assert.False(bus.EightyColumns);
        Assert.False(bus.AltCharSet);
        Assert.False(bus.DoubleHiRes);
    }
}
