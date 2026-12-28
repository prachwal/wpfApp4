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

    private static byte[] CreateRom()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        return rom;
    }
}
