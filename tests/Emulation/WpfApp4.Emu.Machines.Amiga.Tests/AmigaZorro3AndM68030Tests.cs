using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.M68030;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaZorro3AndM68030Tests
{
    private static byte[] MakeDummyRom()
    {
        var rom = new byte[512 * 1024];
        // SSP = $00002000, PC = $00F80008
        rom[1] = 0x00; rom[2] = 0x20; rom[3] = 0x00;
        rom[5] = 0xF8; rom[6] = 0x00; rom[7] = 0x08;
        // NOP at $F80008
        rom[8] = 0x4E; rom[9] = 0x71;
        return rom;
    }

    [Fact]
    public void Zorro3AutoconfigReportsDescriptorAndConfiguresAt40000000()
    {
        var z3 = new AmigaZorro3Autoconfig(32 * 1024 * 1024);
        Assert.True(z3.IsPresentInAutoconfigSpace);
        // er_Type = 0xA1 (ERT_ZORROIII | ERTF_MEMLIST | 32 MiB code 1)
        Assert.Equal(0xAF, z3.ReadByte(AmigaZorro3Autoconfig.StartAddress + 0x000));
        Assert.Equal(0x1F, z3.ReadByte(AmigaZorro3Autoconfig.StartAddress + 0x100));

        // Write low byte then high byte to commit $4000_0000
        z3.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x46, 0x00);
        z3.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x44, 0x40);

        Assert.True(z3.Configured);
        Assert.False(z3.IsPresentInAutoconfigSpace);
        Assert.Equal(0x4000_0000u, z3.BaseAddress);
        Assert.True(z3.ContainsConfiguredAddress(0x4000_0000u));
        Assert.True(z3.ContainsConfiguredAddress(0x41FF_FFFFu));
        Assert.False(z3.ContainsConfiguredAddress(0x4200_0000u));
    }

    [Fact]
    public void AmigaBusWithM68ec030DoesNotWrapHighAddressesAndExposesZ3FastRam()
    {
        var profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m-ec030-32m");
        var amiga = AmigaMachine.Create(profile, MakeDummyRom());

        Assert.IsType<Cpu68030>(amiga.Machine.Cpu);
        Assert.False(((Cpu68030)amiga.Machine.Cpu).HasPmmu);
        Assert.Equal(32 * 1024 * 1024, amiga.Bus.FastRam32.Length);
        Assert.NotNull(amiga.Bus.Z3Autoconfig);

        // Unmapped address above 24-bit must read 0xFF (open bus), never wrap to Chip RAM/ROM.
        Assert.Equal(0xFF, amiga.Bus.PeekByte(0x1000_0000u));
        amiga.Bus.WriteByte(0x1000_0000u, 0xAA, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xFF, amiga.Bus.PeekByte(0x1000_0000u));

        // Configure Z3 Fast RAM at $4000_0000 and verify 32-bit R/W with zero Chip-bus stalls.
        amiga.Bus.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x46, 0x00, M68kFunctionCode.SupervisorData);
        amiga.Bus.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x44, 0x40, M68kFunctionCode.SupervisorData);

        _ = amiga.Bus.TakeStallCycles(100);
        amiga.Bus.WriteLongBigEndian(0x4000_1000u, 0xCAFE_BABEu, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xCAFE_BABEu, amiga.Bus.ReadLongBigEndian(0x4000_1000u, M68kFunctionCode.SupervisorData));
        Assert.Equal(0L, amiga.Bus.TakeStallCycles(100));
    }

    [Fact]
    public void AmigaMachineWithM68030CreatesPmmuCpuAndRoundTripsSnapshot()
    {
        var profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m-030-32m");
        var amiga = AmigaMachine.Create(profile, MakeDummyRom());

        var cpu = Assert.IsType<Cpu68030>(amiga.Machine.Cpu);
        Assert.True(cpu.HasPmmu);

        amiga.Bus.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x46, 0x00, M68kFunctionCode.SupervisorData);
        amiga.Bus.WriteByte(AmigaZorro3Autoconfig.StartAddress + 0x44, 0x40, M68kFunctionCode.SupervisorData);
        amiga.Bus.WriteLongBigEndian(0x4000_0000u, 0x1122_3344u, M68kFunctionCode.SupervisorData);
        cpu.SetRegister("CACR", 0x3313);

        var snap = amiga.Capture();

        var restored = AmigaMachine.Create(profile, MakeDummyRom());
        restored.Restore(snap);

        Assert.Equal(0x3313u, (uint)((Cpu68030)restored.Machine.Cpu).GetRegister("CACR"));
        Assert.True(restored.Bus.Z3Autoconfig!.Configured);
        Assert.Equal(0x1122_3344u, restored.Bus.ReadLongBigEndian(0x4000_0000u, M68kFunctionCode.SupervisorData));
    }
}
