using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaMmuTests
{
    [Fact]
    public void SupervisorSegmentTranslatesUsingSorAndSeventeenBitOffset()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        mmu.SetSegment(0, 0, 0x20, 0x0700);
        LisaTranslation t = mmu.Translate(0x0000_4000, M68kFunctionCode.SupervisorData, write: false);
        Assert.True(t.Valid);
        Assert.Equal(0x0000_8000u, t.PhysicalAddress);
    }

    [Fact]
    public void ReadOnlyAndStackLimitsUseDistinctDirections()
    {
        LisaMmu mmu = new();
        mmu.SetSegment(0, 0, 0, 0x0500);
        Assert.True(mmu.Translate(0x4000, M68kFunctionCode.SupervisorData, false).Valid);
        Assert.True(mmu.Translate(0x4000, M68kFunctionCode.SupervisorData, true).BusError);
        mmu.SetSegment(0, 0, 0, 0x0680);
        Assert.True(mmu.Translate(0x14000, M68kFunctionCode.SupervisorData, true).Valid);
        Assert.True(mmu.Translate(0x4DFF, M68kFunctionCode.SupervisorData, true).BusError);
    }

    [Fact]
    public void UserProgramAndUserDataUseSelectedContexts()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        mmu.SetSegment1Context(1); mmu.SetSegment2Context(2);
        mmu.SetSegment(1, 0, 0x10, 0x0700); mmu.SetSegment(2, 0, 0x30, 0x0700);
        Assert.Equal(0x6000u, mmu.Translate(0x4000, M68kFunctionCode.UserProgram, false).PhysicalAddress);
        Assert.Equal(0xA000u, mmu.Translate(0x4000, M68kFunctionCode.UserData, false).PhysicalAddress);
    }

    [Fact]
    public void SpecialSpaceRomAliasesAndSegmentRegistersWork()
    {
        byte[] rom = new byte[0x4000]; rom[0x123] = 0xA5;
        AppleLisaBus bus = new(rom, 512 * 1024);
        Assert.Equal(0xA5, bus.ReadByte(0x0004_0123, M68kFunctionCode.SupervisorData));
        bus.WriteWordBigEndian(0x0004_8000, 0x0700, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0x0004_8008, 0x0040, M68kFunctionCode.SupervisorData);
        Assert.Equal(new LisaSegment(0x0040, 0x0700), bus.Mmu.GetSegment(0, 2));
    }

    [Fact]
    public void BadLogicalReadStacksGroupZeroFaultAddressDirectionAndFunctionCode()
    {
        byte[] rom = new byte[0x4000];
        rom[0] = 0x00; rom[1] = 0x1F; rom[2] = 0x00; rom[3] = 0x00; // initial SSP $1F0000
        rom[4] = 0x00; rom[5] = 0x00; rom[6] = 0x00; rom[7] = 0x10; // reset PC $10
        rom[8] = 0x00; rom[9] = 0x00; rom[10] = 0x00; rom[11] = 0x20; // bus-error vector
        rom[0x10] = 0x10; rom[0x11] = 0x39; rom[0x12] = 0; rom[0x13] = 0; rom[0x14] = 0x40; rom[0x15] = 0;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        machine.Bus.Mmu.SetSegment(0, 15, 0, 0x0680); // descending supervisor stack in physical RAM
        machine.Machine.Reset();

        _ = machine.Machine.RunInstruction();

        int frame = 0xFFF2;
        Assert.Equal((byte)0x10, machine.Bus.Ram[frame]);
        Assert.Equal((byte)0x35, machine.Bus.Ram[frame + 1]); // read cycle, supervisor data FC
        Assert.Equal((byte)0x27, machine.Bus.Ram[frame + 8]); // reset SR = $2700
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 9]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 2]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 3]);
        Assert.Equal((byte)0x40, machine.Bus.Ram[frame + 4]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 5]);
        Assert.Equal(0x20u, machine.Machine.Cpu.ProgramCounter);
    }
}
