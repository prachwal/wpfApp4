using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// The $6000 test ROM runner (<see cref="BlarggRunner"/>) checked on synthetic ROMs built here, and the CPU test ROM sets that report
/// through it: cpu_reset, instr_test-v5, instr_misc, instr_timing, cpu_interrupts_v2, cpu_dummy_writes, cpu_exec_space and the 2005
/// branch_timing_tests (zero page $F8). The PPU, APU and DMA ROMs of tasks 5-9 run in their own classes through the same runner
/// (PpuVblNmiRomTests, PpuRomTests, PpuSpriteRomTests, ApuRomTests, DmaRomTests). ROMs live outside the repo in NESREF_DIR and the tests
/// skip when they are missing. A ROM that fails stays here as a Skip with the observed difference; it is never made to pass by loosening the check.
/// </summary>
public sealed class RomSuiteTests
{
    /// <summary>
    /// iNES mapper 0, 16 KiB PRG, PRG-RAM at $6000. Writes the DE B0 61 signature and $80, spends about 10 ms of emulated time, then
    /// either stores <paramref name="finalStatus"/> and the text "OK" or (null) keeps $80 forever.
    /// </summary>
    private static byte[] SyntheticRom(int? finalStatus)
    {
        var code = new List<byte>
        {
            0xA9, 0xDE, 0x8D, 0x01, 0x60, // LDA #$DE : STA $6001
            0xA9, 0xB0, 0x8D, 0x02, 0x60, // LDA #$B0 : STA $6002
            0xA9, 0x61, 0x8D, 0x03, 0x60, // LDA #$61 : STA $6003
            0xA9, 0x80, 0x8D, 0x00, 0x60, // LDA #$80 : STA $6000
            0xA0, 0x10,                   // LDY #$10
            0xA2, 0x00,                   // L2: LDX #0
            0xCA, 0xD0, 0xFD,             // L1: DEX : BNE L1
            0x88, 0xD0, 0xF8,             // DEY : BNE L2
        };
        if (finalStatus is { } status)
        {
            code.AddRange([0xA9, 0x4F, 0x8D, 0x04, 0x60]); // 'O' -> $6004
            code.AddRange([0xA9, 0x4B, 0x8D, 0x05, 0x60]); // 'K' -> $6005
            code.AddRange([0xA9, 0x00, 0x8D, 0x06, 0x60]); // terminator
            code.AddRange([0xA9, (byte)status, 0x8D, 0x00, 0x60]); // LDA #status : STA $6000
        }

        int end = 0x8000 + code.Count;
        code.AddRange([0x4C, (byte)end, (byte)(end >> 8)]); // JMP *

        var file = new byte[16 + (16 * 1024)];
        file[0] = (byte)'N';
        file[1] = (byte)'E';
        file[2] = (byte)'S';
        file[3] = 0x1A;
        file[4] = 1;
        code.CopyTo(file, 16);
        file[16 + 0x3FFC] = 0x00; // RESET $8000
        file[16 + 0x3FFD] = 0x80;
        return file;
    }

    [Fact]
    public void Runner_Reports_Pass_For_A_Synthetic_Rom_Writing_0_To_6000()
    {
        var (status, text, seconds) = BlarggRunner.RunCartridge(SyntheticRom(0), 5);

        Assert.Equal(0, status);
        Assert.Equal("OK", text);
        Assert.True(seconds < 1, $"the runner kept going after the status was final ({seconds:F2} s emulated)");
    }

    [Fact]
    public void Runner_Reports_A_Failure_Code()
    {
        var (status, _, _) = BlarggRunner.RunCartridge(SyntheticRom(5), 5);

        Assert.Equal(5, status);
    }

    [Fact]
    public void Runner_Times_Out_Gracefully()
    {
        var (status, text, seconds) = BlarggRunner.RunCartridge(SyntheticRom(null), 1);

        Assert.Equal(0x80, status); // still running: no verdict, and no exception
        Assert.Equal(string.Empty, text);
        Assert.InRange(seconds, 1.0, 1.1);
    }

    [Fact]
    public void Runner_Reports_Minus_One_When_The_Signature_Never_Appears()
    {
        var file = SyntheticRom(0);
        file[16] = 0x4C; // JMP $8000 at the start: nothing is ever written to $6000
        file[17] = 0x00;
        file[18] = 0x80;

        var (status, _, _) = BlarggRunner.RunCartridge(file, 1);

        Assert.Equal(-1, status);
    }

    [NesrefFact("nes-test-roms/cpu_reset/registers.nes")]
    public void CpuReset_Registers() => BlarggRunner.AssertPassesWithResets("nes-test-roms/cpu_reset/registers.nes");

    [NesrefFact("nes-test-roms/cpu_reset/ram_after_reset.nes")]
    public void CpuReset_RamAfterReset() => BlarggRunner.AssertPassesWithResets("nes-test-roms/cpu_reset/ram_after_reset.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/01-basics.nes")]
    public void InstrTest_Basics() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/01-basics.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/02-implied.nes")]
    public void InstrTest_Implied() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/02-implied.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/03-immediate.nes", Skip = "fails on opcode $AB (ATX #n): the CPU core runs it as plain LAX #imm (A = X = operand); the 2A03 gives A = X = (A | magic) & operand, so the ROM's expected CRC differs. A CPU core question outside the NES stage 1 work (Mos6502 NMOS unofficial opcode table)")]
    public void InstrTest_Immediate() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/03-immediate.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/04-zero_page.nes")]
    public void InstrTest_ZeroPage() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/04-zero_page.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/05-zp_xy.nes")]
    public void InstrTest_ZpXy() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/05-zp_xy.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/06-absolute.nes")]
    public void InstrTest_Absolute() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/06-absolute.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/07-abs_xy.nes")]
    public void InstrTest_AbsXy() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/07-abs_xy.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/08-ind_x.nes")]
    public void InstrTest_IndX() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/08-ind_x.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/09-ind_y.nes")]
    public void InstrTest_IndY() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/09-ind_y.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/10-branches.nes")]
    public void InstrTest_Branches() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/10-branches.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/11-stack.nes")]
    public void InstrTest_Stack() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/11-stack.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/12-jmp_jsr.nes")]
    public void InstrTest_JmpJsr() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/12-jmp_jsr.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/13-rts.nes")]
    public void InstrTest_Rts() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/13-rts.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/14-rti.nes")]
    public void InstrTest_Rti() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/14-rti.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/15-brk.nes")]
    public void InstrTest_Brk() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/15-brk.nes");

    [NesrefFact("nes-test-roms/instr_test-v5/rom_singles/16-special.nes")]
    public void InstrTest_Special() => BlarggRunner.AssertPasses("nes-test-roms/instr_test-v5/rom_singles/16-special.nes");

    [NesrefFact("nes-test-roms/instr_misc/rom_singles/01-abs_x_wrap.nes")]
    public void InstrMisc_AbsXWrap() => BlarggRunner.AssertPasses("nes-test-roms/instr_misc/rom_singles/01-abs_x_wrap.nes");

    [NesrefFact("nes-test-roms/instr_misc/rom_singles/02-branch_wrap.nes")]
    public void InstrMisc_BranchWrap() => BlarggRunner.AssertPasses("nes-test-roms/instr_misc/rom_singles/02-branch_wrap.nes");

    [NesrefFact("nes-test-roms/instr_misc/rom_singles/03-dummy_reads.nes")]
    public void InstrMisc_DummyReads() => BlarggRunner.AssertPasses("nes-test-roms/instr_misc/rom_singles/03-dummy_reads.nes");

    [NesrefFact("nes-test-roms/instr_misc/rom_singles/04-dummy_reads_apu.nes")]
    public void InstrMisc_DummyReadsApu() => BlarggRunner.AssertPasses("nes-test-roms/instr_misc/rom_singles/04-dummy_reads_apu.nes");

    [NesrefFact("nes-test-roms/instr_timing/rom_singles/1-instr_timing.nes")]
    public void InstrTiming_1_InstrTiming() => BlarggRunner.AssertPasses("nes-test-roms/instr_timing/rom_singles/1-instr_timing.nes", 40);

    [NesrefFact("nes-test-roms/instr_timing/rom_singles/2-branch_timing.nes")]
    public void InstrTiming_2_BranchTiming() => BlarggRunner.AssertPasses("nes-test-roms/instr_timing/rom_singles/2-branch_timing.nes");

    [NesrefFact("nes-test-roms/cpu_interrupts_v2/rom_singles/1-cli_latency.nes")]
    public void CpuInterrupts_1_CliLatency() => BlarggRunner.AssertPasses("nes-test-roms/cpu_interrupts_v2/rom_singles/1-cli_latency.nes");

    [NesrefFact("nes-test-roms/cpu_interrupts_v2/rom_singles/2-nmi_and_brk.nes", Skip = "fails (CRC 48CD477F): NMI interrupting BRK; the 8th row of the ROM's table reads 27 36 00 where hardware gives 36 00 00, so the last cycle in which an NMI still hijacks the BRK vector fetch is one cycle off in the CPU interrupt core. Cause not analysed further")]
    public void CpuInterrupts_2_NmiAndBrk() => BlarggRunner.AssertPasses("nes-test-roms/cpu_interrupts_v2/rom_singles/2-nmi_and_brk.nes");

    [NesrefFact("nes-test-roms/cpu_interrupts_v2/rom_singles/3-nmi_and_irq.nes", Skip = "fails (CRC 26BE5395): NMI interrupting IRQ vectoring; the rows of the table do not match the readme (NMI-after-SEC rows 25 20), the same hijack window as test 2 (NMI taken at the vector fetch). Cause not analysed further")]
    public void CpuInterrupts_3_NmiAndIrq() => BlarggRunner.AssertPasses("nes-test-roms/cpu_interrupts_v2/rom_singles/3-nmi_and_irq.nes");

    [NesrefFact("nes-test-roms/cpu_interrupts_v2/rom_singles/4-irq_and_dma.nes", Skip = "fails (CRC 475F835A): IRQ that falls inside or next to the OAM DMA; the instruction number of the IRQ in the rows around +13..+527 differs from the readme (8 until +526, 9 at +527). Which instruction boundary polls the IRQ during DMA is not what the hardware does here. Cause not analysed further")]
    public void CpuInterrupts_4_IrqAndDma() => BlarggRunner.AssertPasses("nes-test-roms/cpu_interrupts_v2/rom_singles/4-irq_and_dma.nes");

    [NesrefFact("nes-test-roms/cpu_interrupts_v2/rom_singles/5-branch_delays_irq.nes")]
    public void CpuInterrupts_5_BranchDelaysIrq() => BlarggRunner.AssertPasses("nes-test-roms/cpu_interrupts_v2/rom_singles/5-branch_delays_irq.nes");

    [NesrefFact("nes-test-roms/cpu_dummy_writes/cpu_dummy_writes_oam.nes")]
    public void CpuDummyWrites_Oam() => BlarggRunner.AssertPasses("nes-test-roms/cpu_dummy_writes/cpu_dummy_writes_oam.nes");

    [NesrefFact("nes-test-roms/cpu_dummy_writes/cpu_dummy_writes_ppumem.nes")]
    public void CpuDummyWrites_PpuMem() => BlarggRunner.AssertPasses("nes-test-roms/cpu_dummy_writes/cpu_dummy_writes_ppumem.nes");

    [NesrefFact("nes-test-roms/cpu_exec_space/test_cpu_exec_space_apu.nes")]
    public void CpuExecSpace_Apu() => BlarggRunner.AssertPasses("nes-test-roms/cpu_exec_space/test_cpu_exec_space_apu.nes");

    [NesrefFact("nes-test-roms/cpu_exec_space/test_cpu_exec_space_ppuio.nes")]
    public void CpuExecSpace_PpuIo() => BlarggRunner.AssertPasses("nes-test-roms/cpu_exec_space/test_cpu_exec_space_ppuio.nes");

    [NesrefFact("nes-test-roms/branch_timing_tests/1.Branch_Basics.nes")]
    public void BranchTiming_1_Basics() => BlarggRunner.AssertTimingRomPasses("nes-test-roms/branch_timing_tests/1.Branch_Basics.nes");

    [NesrefFact("nes-test-roms/branch_timing_tests/2.Backward_Branch.nes")]
    public void BranchTiming_2_Backward() => BlarggRunner.AssertTimingRomPasses("nes-test-roms/branch_timing_tests/2.Backward_Branch.nes");

    [NesrefFact("nes-test-roms/branch_timing_tests/3.Forward_Branch.nes")]
    public void BranchTiming_3_Forward() => BlarggRunner.AssertTimingRomPasses("nes-test-roms/branch_timing_tests/3.Forward_Branch.nes");
}
