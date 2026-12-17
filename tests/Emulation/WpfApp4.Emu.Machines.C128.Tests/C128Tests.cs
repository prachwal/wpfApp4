using WpfApp4.Emu.Machines.C128;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128Tests
{
    private static C128Roms Roms()
    {
        var basic = new byte[0x8000];
        var system = new byte[0x4000];
        basic[0] = 0x42;
        system[0x1000] = 0x3E; system[0x1001] = 1; // LD A,1
        system[0x1002] = 0x32; system[0x1003] = 0x05; system[0x1004] = 0xD5; // LD ($D505),A
        system[0x2000] = 0xA9; system[0x2001] = 0; // LDA #0
        system[0x2002] = 0x8D; system[0x2003] = 0x05; system[0x2004] = 0xD5; // STA $D505
        system[0x3FFC] = 0; system[0x3FFD] = 0xE0;
        return new(basic, system, new byte[0x2000], new byte[0x2000], new byte[0x2000]);
    }

    [Fact]
    public void BankRomWriteThroughCommonRamAndPagePointers()
    {
        var bus = new C128Bus(Roms());
        Assert.Equal(0x42, bus.Read8502(0x4000));
        bus.Write8502(0x4000, 0x11);
        bus.Write8502(0xFF00, 0x7E);
        bus.Write8502(0x4000, 0x22);
        Assert.Equal(0x22, bus.Read8502(0x4000));
        bus.Write8502(0xFF00, 0x3E);
        Assert.Equal(0x11, bus.Read8502(0x4000));
        bus.Write8502(0xD506, 0x05);
        bus.Write8502(0xFF00, 0x7E);
        bus.Write8502(0x0200, 0x33);
        Assert.Equal(0x33, bus.ReadPhysical(0x0200));
        bus.Write8502(0xD508, 1);
        bus.Write8502(0xD507, 0x23);
        bus.Write8502(0x0002, 0x55);
        Assert.Equal(0x55, bus.ReadPhysical(0x12302));
    }

    [Fact]
    public void PresetsAndC64ModeFollowRegisterVisibility()
    {
        var bus = new C128Bus(Roms());
        bus.Write8502(0xD502, 0x7F);
        bus.Write8502(0xFF02, 0);
        Assert.Equal(0x7F, bus.Read8502(0xFF00));
        bus.Write8502(0xFF00, 0);
        bus.Write8502(0xD505, 0x41);
        Assert.True(bus.C64Mode);
        bus.Write8502(0xD505, 0);
        Assert.True(bus.C64Mode);
        bus.Reset();
        Assert.False(bus.C64Mode);
        Assert.True(bus.Z80Selected);
    }

    [Fact]
    public void ProcessorsHandOffAtInstructionBoundariesAndRestore()
    {
        var machine = new C128Machine(Roms());
        Assert.True(machine.Z80Active);
        machine.Step(); machine.Step();
        Assert.False(machine.Z80Active);
        var state = machine.Capture();
        machine.Step(); machine.Step();
        Assert.True(machine.Z80Active);
        machine.Restore(state);
        Assert.False(machine.Z80Active);
        machine.Step(); machine.Step();
        Assert.True(machine.Z80Active);
    }

    [Fact]
    public void VdcDataPortAndBlockOperationsWrapAtVideoRamBoundary()
    {
        var vdc = new C128Vdc();
        void Write(byte register, byte value) { vdc.Select(register); vdc.WriteData(value); }
        Write(18, 0x3F); Write(19, 0xFF); Write(31, 0x5A);
        Write(24, 0); Write(30, 2);
        Write(18, 0); Write(19, 0); vdc.Select(31);
        Assert.Equal(0x5A, vdc.ReadData());
        Assert.Equal(0x5A, vdc.ReadData());
        Assert.Equal(0, vdc.ReadData());
        Write(18, 0); Write(19, 8); Write(32, 0); Write(33, 0); Write(24, 0x80); Write(30, 3);
        Write(18, 0); Write(19, 8); vdc.Select(31);
        Assert.Equal(0x5A, vdc.ReadData());
    }
}
