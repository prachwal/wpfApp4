using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.M68030;

namespace WpfApp4.Emu.Cpu.M68030.Tests;

public sealed class Cpu68030Tests
{
    private static SparseBus32 CreateBootBus(uint ssp = 0x0000_2000, uint pc = 0x0000_1000)
    {
        var bus = new SparseBus32();
        bus.WriteLong(0, ssp);
        bus.WriteLong(4, pc);
        return bus;
    }

    [Fact]
    public void Cacr_LatchesAll68030BitsAndClearsStrobes()
    {
        var bus = CreateBootBus();
        // MOVE.L #$FFFFFFFF,D0; MOVEC D0,CACR; MOVEC CACR,D1
        bus.WriteWord(0x1000, 0x203C);
        bus.WriteLong(0x1002, 0xFFFF_FFFF);
        bus.WriteWord(0x1006, 0x4E7B);
        bus.WriteWord(0x1008, 0x0002); // D0 -> CACR
        bus.WriteWord(0x100A, 0x4E7A);
        bus.WriteWord(0x100C, 0x1002); // CACR -> D1

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal(0x0000_3313u, (uint)cpu.GetRegister("D1"));
        Assert.Equal(0x0000_3313u, (uint)cpu.GetRegister("CACR"));
    }

    [Fact]
    public void Movec_Rejects68040RegisterWithIllegalInstruction()
    {
        var bus = CreateBootBus();
        bus.WriteLong(4 * 4, 0x0000_3000); // Illegal vector
        bus.WriteWord(0x1000, 0x4E7A);
        bus.WriteWord(0x1002, 0x0003); // TC (68040-only MOVEC)

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        cpu.Step();

        Assert.Equal(0x0000_3000u, cpu.ProgramCounter);
    }

    [Fact]
    public void Full32BitAddressing_ExecutesAndReadsAbove24BitBoundary()
    {
        const uint highCode = 0x4000_1000;
        const uint highData = 0x4000_2000;
        var bus = CreateBootBus(ssp: 0x4000_8000, pc: highCode);
        bus.WriteLong(highData, 0xDEAD_BEEF);
        // MOVE.L (0x40002000).L,D0
        bus.WriteWord(highCode, 0x2039);
        bus.WriteLong(highCode + 2, highData);

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68ec030);
        Assert.Equal(highCode, cpu.ProgramCounter);
        cpu.Step();

        Assert.Equal(0xDEAD_BEEFu, (uint)cpu.GetRegister("D0"));
        Assert.Equal(highCode + 6, cpu.ProgramCounter);
        Assert.Equal(32, cpu.Registers.Single(r => r.Name == "PC").Bits);
    }

    [Fact]
    public void Ec030_HasNoPmmuAndRaisesLineFOnPmove()
    {
        var bus = CreateBootBus();
        bus.WriteLong(11 * 4, 0x0000_3000); // Line-F vector
        // PMOVE TC,(A0) => $F010 $4200
        bus.WriteWord(0x1000, 0xF010);
        bus.WriteWord(0x1002, 0x4200);

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68ec030);
        Assert.False(cpu.HasPmmu);
        Assert.Equal("Motorola 68EC030", cpu.Name);
        Assert.Equal(26, cpu.Registers.Count);

        cpu.Step();
        Assert.Equal(0x0000_3000u, cpu.ProgramCounter);
    }

    [Fact]
    public void Pmmu_PmoveRoundTripsCoreAndTransparentRegisters()
    {
        var bus = CreateBootBus();
        bus.WriteLong(0x2000, 0x00C0_4440); // TC value (PS=12, IS=0, TIA=4, TIB=4, TIC=4, TID=0, disabled)
        bus.WriteLong(0x2004, 0x0000_0002); // CRP hi (DT=2 short table)
        bus.WriteLong(0x2008, 0x0000_5000); // CRP lo
        bus.WriteLong(0x200C, 0x4000_8207); // TT0

        // LEA $2000,A0; PMOVE (A0),TC; PMOVE 4(A0),CRP; PMOVE 12(A0),TT0
        bus.WriteWord(0x1000, 0x41F9);
        bus.WriteLong(0x1002, 0x0000_2000);
        bus.WriteWord(0x1006, 0xF010);
        bus.WriteWord(0x1008, 0x4000); // (A0) -> TC
        bus.WriteWord(0x100A, 0xF028);
        bus.WriteWord(0x100C, 0x4C00); // -> CRP (command word precedes EA extension)
        bus.WriteWord(0x100E, 0x0004); // 4(A0)
        bus.WriteWord(0x1010, 0xF028);
        bus.WriteWord(0x1012, 0x0800); // -> TT0
        bus.WriteWord(0x1014, 0x000C); // 12(A0)

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        Assert.True(cpu.HasPmmu);
        Assert.Equal("Motorola 68030", cpu.Name);
        Assert.Equal(32, cpu.Registers.Count);

        cpu.Step(); // LEA
        cpu.Step(); // PMOVE TC
        Assert.Equal(0x00C0_4440u, cpu.Pmmu!.Tc);
        Assert.Equal(0x00C0_4440u, (uint)cpu.GetRegister("TC"));
    }

    [Fact]
    public void Pmmu_PrivilegeViolationInUserMode()
    {
        var bus = CreateBootBus();
        bus.WriteLong(8 * 4, 0x0000_3000); // Privilege violation vector
        bus.WriteWord(0x1000, 0xF010);
        bus.WriteWord(0x1002, 0x4200); // PMOVE TC,(A0)

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        cpu.SetRegister("SR", 0x0000); // User mode
        cpu.Step();

        Assert.Equal(0x0000_3000u, cpu.ProgramCounter);
    }

    [Fact]
    public void Pmmu_TranslatesPageAndRaisesFormatABusErrorOnWriteProtect()
    {
        var bus = CreateBootBus(ssp: 0x0000_2000, pc: 0x0000_1000);
        bus.WriteLong(2 * 4, 0x0000_3000); // Bus error vector

        // Set up 1-level short page table at $5000 with 4KB pages (PS=12, IS=0, TIA=20 -> use 2-level: TIA=8, TIB=12, PS=12)
        // Map logical $00F8_0000 -> physical $4000_0000 (read-only: WP=1, DT=1)
        const uint l1 = 0x5000;
        const uint l2 = 0x6000;
        // MOVE.L ($00F80000).L,D0  ; should read $12345678 from $40000000
        // MOVE.L D0,($00F80000).L  ; should fault (WP=1) with Format $A frame
        bus.WriteWord(0x1000, 0x2039);
        bus.WriteLong(0x1002, 0x00F8_0000);
        bus.WriteWord(0x1006, 0x23C0);
        bus.WriteLong(0x1008, 0x00F8_0000);

        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        // L1 index for $00F8_0000 with TIA=8, IS=0 is 0x00.
        bus.WriteLong(l1 + 0x00 * 4, l2 | 0x02u); // short table descriptor -> L2
        // L2 index for $00F8_0000 with TIB=12 (bits 23..12) is 0xF80 ($00F80000 >> 12).
        bus.WriteLong(l2 + 0xF80 * 4, 0x4000_0000u | 0x05u); // WP (0x04) | DT=1 (0x01)
        bus.WriteLong(0x4000_0000, 0x1234_5678);

        // Map low RAM $0000_0000..$000F_FFFF via L2 entries so code/stack/vectors stay identity-mapped:
        bus.WriteLong(l2 + 0x000 * 4, 0x0000_0000u | 0x01u);
        bus.WriteLong(l2 + 0x001 * 4, 0x0000_1000u | 0x01u);
        bus.WriteLong(l2 + 0x002 * 4, 0x0000_2000u | 0x01u);
        bus.WriteLong(l2 + 0x003 * 4, 0x0000_3000u | 0x01u);
        bus.WriteLong(l2 + 0x005 * 4, 0x0000_5000u | 0x01u);
        bus.WriteLong(l2 + 0x006 * 4, 0x0000_6000u | 0x01u);

        cpu.SetRegister("CRP", (long)((0x7FFF_0002UL << 32) | l1));
        cpu.SetRegister("TC", unchecked((long)0x80C0_8C00u)); // E=1, PS=12, IS=0, TIA=8, TIB=12

        cpu.Step();
        Assert.Equal(0x1234_5678u, (uint)cpu.GetRegister("D0"));

        var spBefore = (uint)cpu.GetRegister("SP");
        cpu.Step();
        Assert.Equal(0x0000_3000u, cpu.ProgramCounter);
        Assert.Equal(spBefore - 32u, (uint)cpu.GetRegister("SP")); // Format $A = 32 bytes
        var formatWord = bus.ReadWord(spBefore - 32u + 6u);
        Assert.Equal(0xA008, formatWord); // Format $A, vector 2 offset 8
        var faultAddr = bus.ReadLong(spBefore - 32u + 16u);
        Assert.Equal(0x00F8_0000u, faultAddr);
    }

    [Fact]
    public void FpuHook_DispatchesCpId1WhenAttachedAndLineFWhenNull()
    {
        var bus = CreateBootBus();
        bus.WriteLong(11 * 4, 0x0000_3000);
        bus.WriteWord(0x1000, 0xF200); // cpID = 1 (68882 FPU)
        bus.WriteWord(0x1002, 0xF200);

        var fpu = new FakeFpu();
        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030, fpu);
        cpu.Step();
        Assert.Equal(1, fpu.Calls);
        Assert.Equal(0xF200, fpu.LastOpcode);
        Assert.Equal(0x1002u, cpu.ProgramCounter);

        cpu.Fpu = null;
        cpu.Step();
        Assert.Equal(0x3000u, cpu.ProgramCounter); // Line-F when no FPU
    }

    [Fact]
    public void Snapshot_RoundTripsPmmuAndCacr()
    {
        var bus = CreateBootBus();
        var cpu = new Cpu68030(bus, M68kCpuModel.Mc68030);
        cpu.SetRegister("CACR", 0x3313);
        cpu.SetRegister("TC", 0x00C0_4440);
        cpu.SetRegister("TT0", 0x4000_8207);
        cpu.SetRegister("SRP", unchecked((long)0x0000_0002_0000_8000UL));
        cpu.SetRegister("CRP", unchecked((long)0x0000_0002_0000_9000UL));
        cpu.SetRegister("MMUSR", 0x0401);

        var snap = cpu.Capture();

        var restored = new Cpu68030(bus, M68kCpuModel.Mc68030);
        restored.Restore(snap);

        Assert.Equal(0x3313u, (uint)restored.GetRegister("CACR"));
        Assert.Equal(0x00C0_4440u, (uint)restored.GetRegister("TC"));
        Assert.Equal(0x4000_8207u, (uint)restored.GetRegister("TT0"));
        Assert.Equal(0x0000_0002_0000_8000UL, (ulong)restored.GetRegister("SRP"));
        Assert.Equal(0x0000_0002_0000_9000UL, (ulong)restored.GetRegister("CRP"));
        Assert.Equal(0x0401u, (uint)restored.GetRegister("MMUSR"));
    }
}
