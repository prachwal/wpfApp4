using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaMemoryExpansionTests
{
    [Theory]
    [InlineData(AmigaZorroFastRamSize.Fast2M, 0x06, 0x00200000u)]
    [InlineData(AmigaZorroFastRamSize.Fast4M, 0x07, 0x00200000u)]
    [InlineData(AmigaZorroFastRamSize.Fast8M, 0x00, 0x00200000u)]
    public void ZorroIIFastRamConfiguresViaAutoconfigAndResetsProperly(AmigaZorroFastRamSize size, byte expectedSizeCode, uint baseAddress)
    {
        AmigaProfile profile = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");
        AmigaMemoryConfiguration config = new(AmigaTrapdoorModule.Slow512KWithRtc, size);
        AmigaMachine machine = AmigaMachine.Create(profile, CreateRom(), config);
        AmigaBus bus = machine.Bus;

        Assert.Equal((int)size, bus.FastRam.Length);
        Assert.NotNull(bus.Autoconfig);
        Assert.Equal(512 * 1024, bus.SlowRam.Length);
        Assert.NotNull(bus.Rtc);

        // Before configuration: er_Type = 0xE0 | sizeCode in high nibbles of $E80000 / $E80002.
        Assert.Equal(0xEF, bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));
        Assert.Equal((byte)((expectedSizeCode << 4) | 0x0F), bus.ReadByte(0xE80002, M68kFunctionCode.SupervisorData));

        // Configure base address ($200000): low nibble $4A first, high nibble $48 commits.
        bus.WriteByte(0xE8004A, (byte)(((baseAddress >> 16) & 0x0F) << 4), M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE80048, (byte)(((baseAddress >> 20) & 0x0F) << 4), M68kFunctionCode.SupervisorData);

        Assert.True(bus.Autoconfig!.Configured);
        Assert.Equal(baseAddress, bus.Autoconfig.BaseAddress);
        Assert.Equal(0xFF, bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));

        // Write and read first and last bytes of Fast RAM.
        uint lastAddress = baseAddress + (uint)size - 1;
        bus.WriteByte(baseAddress, 0x5A, M68kFunctionCode.SupervisorData);
        bus.WriteByte(lastAddress, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x5A, bus.ReadByte(baseAddress, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xA5, bus.ReadByte(lastAddress, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x5A, bus.PeekByte(baseAddress));

        // Snapshot round-trip preserves configured Fast RAM state.
        AmigaBusSnapshot snap = bus.Capture();
        bus.WriteByte(baseAddress, 0x11, M68kFunctionCode.SupervisorData);
        bus.OnResetInstruction();
        Assert.False(bus.Autoconfig.Configured);
        Assert.Equal(0xEF, bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));

        bus.Restore(snap);
        Assert.True(bus.Autoconfig.Configured);
        Assert.Equal(0x5A, bus.ReadByte(baseAddress, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void ZorroIIFastRamIncursZeroDmaStallCyclesUnderBlitterNasty()
    {
        AmigaProfile profile = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");
        AmigaMemoryConfiguration config = new(AmigaTrapdoorModule.None, AmigaZorroFastRamSize.Fast2M);
        AmigaMachine machine = AmigaMachine.Create(profile, CreateRom(), config);
        AmigaBus bus = machine.Bus;

        bus.WriteByte(0xE8004A, 0x00, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE80048, 0x20, M68kFunctionCode.SupervisorData); // $200000

        // Start a BLTPRI=1 blit that would stall Chip/Slow RAM accesses.
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x096, 0x8640, M68kFunctionCode.SupervisorData); // DMAEN | BLTEN | BLTPRI
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x040, 0x09F0, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x058, 0x1010, M68kFunctionCode.SupervisorData);
        bus.TakeStallCycles(0);

        bus.WriteWordBigEndian(0x200000, 0x1234, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0x200000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.TakeStallCycles(8));
    }

    [Fact]
    public void AutoconfigShutUpHidesBoardWithoutMappingFastRam()
    {
        AmigaProfile profile = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");
        AmigaMachine machine = AmigaMachine.Create(profile, CreateRom(), new(SideFastRam: AmigaZorroFastRamSize.Fast2M));
        AmigaBus bus = machine.Bus;

        bus.WriteByte(0xE8004C, 0x00, M68kFunctionCode.SupervisorData);
        Assert.True(bus.Autoconfig!.ShutUp);
        Assert.False(bus.Autoconfig.Configured);
        Assert.Equal(0xFF, bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void TrapdoorValidationMatchesPhysicalBoardSockets()
    {
        AmigaProfile a500 = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");
        AmigaProfile a500Plus = AmigaProfile.All.First(p => p.Id == "a500plus-pal-1m");

        // A500 OCS allows Slow RAM modules, rejects A500+ Chip1M trapdoor module.
        Assert.True(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Slow512KWithRtc));
        Assert.True(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Slow1M));
        Assert.False(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Chip1M));
        Assert.Throws<ArgumentException>(() => AmigaMachine.Create(a500, CreateRom(), new(AmigaTrapdoorModule.Chip1M)));

        // A500+ ECS allows Chip1M trapdoor module, rejects Slow RAM modules.
        Assert.True(a500Plus.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Chip1M));
        Assert.False(a500Plus.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Slow512K));
        Assert.Throws<ArgumentException>(() => AmigaMachine.Create(a500Plus, CreateRom(), new(AmigaTrapdoorModule.Slow512KWithRtc)));

        // A500+ with Chip1M trapdoor expands total Chip RAM to 2 MiB with RTC on board.
        AmigaMachine expanded = AmigaMachine.Create(a500Plus, CreateRom(), new(AmigaTrapdoorModule.Chip1M, AmigaZorroFastRamSize.Fast4M));
        Assert.Equal(2048 * 1024, expanded.Bus.ChipRam.Length);
        Assert.Empty(expanded.Bus.SlowRam);
        Assert.Equal(4096 * 1024, expanded.Bus.FastRam.Length);
        Assert.NotNull(expanded.Bus.Rtc);
    }

    [Fact]
    public void A1000ProfileUsesOcs512KChipWithoutRtcOrIde()
    {
        AmigaProfile a1000 = AmigaProfile.All.First(p => p.Id == "a1000-pal-512k");
        AmigaMachine machine = AmigaMachine.Create(a1000, CreateRom());

        Assert.Equal(512 * 1024, machine.Bus.ChipRam.Length);
        Assert.Empty(machine.Bus.SlowRam);
        Assert.Null(machine.Bus.Rtc);
        Assert.Null(machine.Bus.GayleIde);
        Assert.False(machine.Bus.Custom.IsEcs);
        Assert.Equal(0xFFFF, machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x07C, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void A1200TrapdoorOptionsConfigureAutoconfigFastRamAndRtc()
    {
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");
        AmigaProfile a500 = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");

        Assert.False(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.RtcOnly));
        Assert.False(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Fast4MWithRtc));
        Assert.False(a500.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Fast8MWithRtc));
        Assert.False(a500.IsPcmciaCardAllowed(AmigaPcmciaCard.Sram1M));
        Assert.Throws<ArgumentException>(() => AmigaMachine.Create(a500, CreateRom(), new(PcmciaCard: AmigaPcmciaCard.Sram1M)));

        // Reject simultaneous trapdoor Fast RAM and side Zorro Fast RAM.
        Assert.Throws<ArgumentException>(() => AmigaMachine.Create(a1200, CreateRom(),
            new(AmigaTrapdoorModule.Fast4MWithRtc, AmigaZorroFastRamSize.Fast2M)));
        Assert.Throws<ArgumentException>(() => AmigaMachine.Create(a1200, CreateRom(),
            new(AmigaTrapdoorModule.Fast8MWithRtc, AmigaZorroFastRamSize.Fast4M)));

        // RtcOnly: no Fast RAM, RTC present.
        AmigaMachine rtcOnly = AmigaMachine.Create(a1200, CreateRom(), new(AmigaTrapdoorModule.RtcOnly));
        Assert.Empty(rtcOnly.Bus.FastRam);
        Assert.Null(rtcOnly.Bus.Autoconfig);
        Assert.NotNull(rtcOnly.Bus.Rtc);

        // Fast4MWithRtc: 4 MiB Autoconfig Fast RAM + RTC.
        AmigaMachine fast4m = AmigaMachine.Create(a1200, CreateRom(), new(AmigaTrapdoorModule.Fast4MWithRtc));
        Assert.Equal(4 * 1024 * 1024, fast4m.Bus.FastRam.Length);
        Assert.NotNull(fast4m.Bus.Autoconfig);
        Assert.NotNull(fast4m.Bus.Rtc);
        Assert.Equal(0xEF, fast4m.Bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x7F, fast4m.Bus.ReadByte(0xE80002, M68kFunctionCode.SupervisorData));

        // Fast8MWithRtc: 8 MiB Autoconfig Fast RAM + RTC.
        AmigaMachine fast8m = AmigaMachine.Create(a1200, CreateRom(), new(AmigaTrapdoorModule.Fast8MWithRtc));
        Assert.Equal(8 * 1024 * 1024, fast8m.Bus.FastRam.Length);
        Assert.NotNull(fast8m.Bus.Autoconfig);
        Assert.NotNull(fast8m.Bus.Rtc);
        Assert.Equal(0xEF, fast8m.Bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x0F, fast8m.Bus.ReadByte(0xE80002, M68kFunctionCode.SupervisorData));
    }

    [Theory]
    [InlineData(AmigaPcmciaCard.Sram1M, 0x0D)]
    [InlineData(AmigaPcmciaCard.Sram2M, 0x06)]
    [InlineData(AmigaPcmciaCard.Sram4M, 0x0E)]
    public void A1200PcmciaSramMapsAt600000WithZeroChipStallsAndValidCis(AmigaPcmciaCard card, byte expectedSizeByte)
    {
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(a1200, CreateRom(), new(PcmciaCard: card));
        AmigaBus bus = machine.Bus;
        AmigaPcmciaSlot pcmcia = bus.Pcmcia!;

        Assert.True(pcmcia.IsCardActive);
        Assert.True(pcmcia.IsMemoryMapped);
        Assert.Equal((int)card, pcmcia.SramBytes);

        // Verify minimal PCMCIA 2.0 CIS on even bytes of attribute memory ($A00000).
        Assert.Equal(0x01, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 0, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 1, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x03, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 2, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x63, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 4, M68kFunctionCode.SupervisorData));
        Assert.Equal(expectedSizeByte, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 6, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 8, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart + 10, M68kFunctionCode.SupervisorData));

        // Start a BLTPRI=1 blit that would stall Chip RAM accesses.
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x096, 0x8640, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x040, 0x09F0, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x058, 0x1010, M68kFunctionCode.SupervisorData);
        bus.TakeStallCycles(0);

        uint first = AmigaPcmciaSlot.CommonMemoryStart;
        uint last = first + (uint)card - 1;
        bus.WriteByte(first, 0x3C, M68kFunctionCode.SupervisorData);
        bus.WriteByte(last, 0xC3, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x3C, bus.ReadByte(first, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xC3, bus.ReadByte(last, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.TakeStallCycles(8));

        // No aliasing past SRAM end.
        if (last + 1 < AmigaPcmciaSlot.CommonMemoryEnd)
            Assert.Equal(0xFF, bus.ReadByte(last + 1, M68kFunctionCode.SupervisorData));

        // 68k RESET clears registers only, preserving SRAM contents.
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x8000, 0x01, M68kFunctionCode.SupervisorData); // unmap common memory
        Assert.False(pcmcia.IsMemoryMapped);
        Assert.Equal(0xFF, bus.ReadByte(first, M68kFunctionCode.SupervisorData));
        bus.OnResetInstruction();
        Assert.True(pcmcia.IsMemoryMapped);
        Assert.Equal(0x3C, bus.ReadByte(first, M68kFunctionCode.SupervisorData));

        // Snapshot round-trip preserves PCMCIA SRAM and registers.
        AmigaBusSnapshot snap = bus.Capture();
        bus.Reset();
        Assert.Equal(0x00, bus.ReadByte(first, M68kFunctionCode.SupervisorData));
        bus.Restore(snap);
        Assert.Equal(0x3C, bus.ReadByte(first, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void A1200PcmciaCompatibleWith4MTrapdoorAndDisabledBy8MTrapdoor()
    {
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");

        // 4M trapdoor Fast RAM ($200000-$5FFFFF) coexists with 2M PCMCIA SRAM ($600000-$7FFFFF).
        AmigaMachine with4m = AmigaMachine.Create(a1200, CreateRom(),
            new(AmigaTrapdoorModule.Fast4MWithRtc, AmigaZorroFastRamSize.None, AmigaPcmciaCard.Sram2M));
        with4m.Bus.WriteByte(0xE8004A, 0x00, M68kFunctionCode.SupervisorData);
        with4m.Bus.WriteByte(0xE80048, 0x20, M68kFunctionCode.SupervisorData); // $200000
        Assert.True(with4m.Bus.Pcmcia!.IsCardActive);
        Assert.Equal(2 * 1024 * 1024, with4m.Bus.Pcmcia.SramBytes);
        with4m.Bus.WriteByte(0x200000, 0xAA, M68kFunctionCode.SupervisorData);
        with4m.Bus.WriteByte(0x600000, 0x55, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xAA, with4m.Bus.ReadByte(0x200000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x55, with4m.Bus.ReadByte(0x600000, M68kFunctionCode.SupervisorData));

        // 8M trapdoor Fast RAM ($200000-$9FFFFF) suppresses PCMCIA card.
        AmigaMachine with8m = AmigaMachine.Create(a1200, CreateRom(),
            new(AmigaTrapdoorModule.Fast8MWithRtc, AmigaZorroFastRamSize.None, AmigaPcmciaCard.Sram2M));
        Assert.True(with8m.Bus.Pcmcia!.IsSuppressedByFastRam);
        Assert.False(with8m.Bus.Pcmcia.IsCardActive);
        Assert.Equal(0, with8m.Bus.Pcmcia.SramBytes);
        Assert.Equal(0xFF, with8m.Bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, with8m.Bus.ReadByte(AmigaPcmciaSlot.ResetSpaceStart, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void A1200GaylePcmciaRegistersAndControlSpaceDoNotCollideWithCias()
    {
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(a1200, CreateRom(), new(PcmciaCard: AmigaPcmciaCard.Sram1M));
        AmigaBus bus = machine.Bus;

        // Write a known marker into CIA-B DDRB ($BFD300) and verify PCMCIA control space reads/writes don't touch it.
        bus.WriteByte(0xBFD300, 0x5A, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x01, bus.ReadByte(AmigaPcmciaSlot.AttributeMemoryStart, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(AmigaPcmciaSlot.IoSpaceStart, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x00, bus.ReadByte(AmigaPcmciaSlot.ResetSpaceStart, M68kFunctionCode.SupervisorData));
        bus.WriteByte(AmigaPcmciaSlot.AttributeMemoryStart, 0xFF, M68kFunctionCode.SupervisorData);
        bus.WriteByte(AmigaPcmciaSlot.IoSpaceStart, 0xFF, M68kFunctionCode.SupervisorData);
        bus.WriteByte(AmigaPcmciaSlot.ResetSpaceStart, 0xFF, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x5A, bus.ReadByte(0xBFD300, M68kFunctionCode.SupervisorData));

        // Gayle status ($DA8000) reports card detected (bit 6).
        byte status = bus.ReadByte(AmigaGayleIde.IdeStart + 0x8000, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x40, status & 0x40);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0xB000, 0x05, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x05, bus.ReadByte(AmigaGayleIde.IdeStart + 0xB000, M68kFunctionCode.SupervisorData));
    }

    private static byte[] CreateRom()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        return rom;
    }
}
