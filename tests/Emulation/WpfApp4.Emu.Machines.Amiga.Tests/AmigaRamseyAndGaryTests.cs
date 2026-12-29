using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68030;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaRamseyAndGaryTests
{
    private static byte[] MakeDummyRom()
    {
        var rom = new byte[512 * 1024];
        rom[1] = 0x00; rom[2] = 0x20; rom[3] = 0x00;
        rom[5] = 0xF8; rom[6] = 0x00; rom[7] = 0x08;
        rom[8] = 0x4E; rom[9] = 0x71;
        return rom;
    }

    [Fact]
    public void RamseyControlBitsAreWritableAndSizeBitIsReadOnly()
    {
        var rg = new AmigaRamseyAndGary(16 * 1024 * 1024);
        Assert.Equal(AmigaRamseyAndGary.RamseyVersion04, rg.ReadByte(0xDE0043));
        Assert.Equal(0x08, rg.ReadByte(0xDE0003) & 0x08); // RAMSIZE=1 for 16 MiB

        rg.WriteByte(0xDE0003, 0x07); // PAGE|BURST|WRAP (attempts to clear RAMSIZE)
        Assert.Equal(0x0F, rg.ReadByte(0xDE0003)); // bits 0..2 set, RAMSIZE stays 1
    }

    [Fact]
    public void GaryIdShiftsOut0x90MsbFirst()
    {
        var rg = new AmigaRamseyAndGary(16 * 1024 * 1024);
        rg.WriteByte(0xDE1002, 0x00); // reset shift register
        int id = 0;
        for (int i = 0; i < 8; i++)
            id = (id << 1) | ((rg.ReadByte(0xDE1002) & 0x80) != 0 ? 1 : 0);
        Assert.Equal(AmigaRamseyAndGary.GaryIdValue, (byte)id);
    }

    [Fact]
    public void GaryColdStartSurvivesSoftResetButClearsOnHardReset()
    {
        var rg = new AmigaRamseyAndGary(16 * 1024 * 1024);
        rg.WriteByte(0xDE0002, 0x80);
        rg.SoftReset();
        Assert.Equal(0x80, rg.ReadByte(0xDE0002));
        rg.HardReset();
        Assert.Equal(0x00, rg.ReadByte(0xDE0002));
    }

    [Fact]
    public void A3000MapsMotherboardFastRamAt07000000WithoutChipStall()
    {
        var profile = AmigaProfile.All.Single(p => p.Id == "a3000-pal-2m-16m");
        var amiga = AmigaMachine.Create(profile, MakeDummyRom());

        var cpu = Assert.IsType<Cpu68030>(amiga.Machine.Cpu);
        Assert.True(cpu.HasPmmu);
        Assert.NotNull(amiga.Bus.RamseyAndGary);
        Assert.NotNull(amiga.Bus.Scsi);
        Assert.Same(amiga.Bus.Scsi.Disk, amiga.Bus.HardDisk);
        Assert.Equal(16 * 1024 * 1024, amiga.Bus.FastRam32.Length);

        _ = amiga.Bus.TakeStallCycles(100);
        amiga.Bus.WriteLongBigEndian(0x0700_1000u, 0x1234_ABCDu, M68kFunctionCode.SupervisorData);
        amiga.Bus.WriteLongBigEndian(0x07FF_FFF0u, 0xCAFE_BABEu, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x1234_ABCDu, amiga.Bus.ReadLongBigEndian(0x0700_1000u, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xCAFE_BABEu, amiga.Bus.ReadLongBigEndian(0x07FF_FFF0u, M68kFunctionCode.SupervisorData));
        Assert.Equal(0L, amiga.Bus.TakeStallCycles(100));

        // $DE0000..$DEFFFF must not mirror $DFF000 custom chips
        amiga.Bus.WriteWordBigEndian(0xDFF09A, 0x7FFF, M68kFunctionCode.SupervisorData);
        amiga.Bus.WriteByte(0xDE0003, 0x07, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0F, amiga.Bus.ReadByte(0xDE0003, M68kFunctionCode.SupervisorData));
    }
}
