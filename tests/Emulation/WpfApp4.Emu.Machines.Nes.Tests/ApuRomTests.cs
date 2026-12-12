using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// blargg's APU test ROMs (frame counter, length counters, IRQ flag, reset state). ROMs live outside the repo in NESREF_DIR and the
/// tests skip when they are missing. The 2005 set reports in zero page ($F0: 1 = passed, otherwise the failure number) and ends in
/// a jump to itself; the newer apu_test and apu_reset report through $6000 (0 = passed) and apu_reset asks for the reset button
/// ($6000 = $81), which <see cref="RunWithResets"/> presses after 100 ms. A timeout fails the test; the apu_mixer ROMs are judged by ear and stay skipped.
/// </summary>
public sealed class ApuRomTests
{
    private const string Blargg2005 = "nes-test-roms/blargg_apu_2005.07.30/";
    private const string Pal2005 = "nes-test-roms/pal_apu_tests/";
    private const string ApuTestSingles = "nes-test-roms/apu_test/rom_singles/";
    private const string ApuReset = "nes-test-roms/apu_reset/";
    private const string ApuMixer = "nes-test-roms/apu_mixer/";
    private const int ResultAddress = 0xF0; // `result` of the 2005 devcart prefix (found by running the ROMs)
    private const int PalResultAddress = 0xF8; // `result = $f8` in pal_apu_tests/source/validation.a

    [NesrefFact(Blargg2005 + "01.len_ctr.nes")]
    public void Blargg2005_01_LenCtr() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "01.len_ctr.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "02.len_table.nes")]
    public void Blargg2005_02_LenTable() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "02.len_table.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "03.irq_flag.nes")]
    public void Blargg2005_03_IrqFlag() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "03.irq_flag.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "04.clock_jitter.nes")]
    public void Blargg2005_04_ClockJitter() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "04.clock_jitter.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "05.len_timing_mode0.nes")]
    public void Blargg2005_05_LenTimingMode0() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "05.len_timing_mode0.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "06.len_timing_mode1.nes")]
    public void Blargg2005_06_LenTimingMode1() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "06.len_timing_mode1.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "07.irq_flag_timing.nes")]
    public void Blargg2005_07_IrqFlagTiming() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "07.irq_flag_timing.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "08.irq_timing.nes")]
    public void Blargg2005_08_IrqTiming() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "08.irq_timing.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "09.reset_timing.nes")]
    public void Blargg2005_09_ResetTiming() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "09.reset_timing.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "10.len_halt_timing.nes")]
    public void Blargg2005_10_LenHaltTiming() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "10.len_halt_timing.nes", ResultAddress);

    [NesrefFact(Blargg2005 + "11.len_reload_timing.nes")]
    public void Blargg2005_11_LenReloadTiming() => BlarggRunner.AssertTimingRomPasses(Blargg2005 + "11.len_reload_timing.nes", ResultAddress);

    // PAL frame counter timing: the same ROMs for the 2A07, run on the PAL profile.
    [NesrefFact(Pal2005 + "01.len_ctr.nes")]
    public void Pal2005_01_LenCtr() => AssertSelfJumpRomPasses(Pal2005 + "01.len_ctr.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "02.len_table.nes")]
    public void Pal2005_02_LenTable() => AssertSelfJumpRomPasses(Pal2005 + "02.len_table.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "03.irq_flag.nes")]
    public void Pal2005_03_IrqFlag() => AssertSelfJumpRomPasses(Pal2005 + "03.irq_flag.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "04.clock_jitter.nes")]
    public void Pal2005_04_ClockJitter() => AssertSelfJumpRomPasses(Pal2005 + "04.clock_jitter.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "05.len_timing_mode0.nes")]
    public void Pal2005_05_LenTimingMode0() => AssertSelfJumpRomPasses(Pal2005 + "05.len_timing_mode0.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "06.len_timing_mode1.nes")]
    public void Pal2005_06_LenTimingMode1() => AssertSelfJumpRomPasses(Pal2005 + "06.len_timing_mode1.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "07.irq_flag_timing.nes")]
    public void Pal2005_07_IrqFlagTiming() => AssertSelfJumpRomPasses(Pal2005 + "07.irq_flag_timing.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "08.irq_timing.nes")]
    public void Pal2005_08_IrqTiming() => AssertSelfJumpRomPasses(Pal2005 + "08.irq_timing.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "10.len_halt_timing.nes")]
    public void Pal2005_10_LenHaltTiming() => AssertSelfJumpRomPasses(Pal2005 + "10.len_halt_timing.nes", PalProfile, PalResultAddress);

    [NesrefFact(Pal2005 + "11.len_reload_timing.nes")]
    public void Pal2005_11_LenReloadTiming() => AssertSelfJumpRomPasses(Pal2005 + "11.len_reload_timing.nes", PalProfile, PalResultAddress);

    [NesrefFact(ApuTestSingles + "1-len_ctr.nes")]
    public void ApuTest_1_LenCtr() => RunWithResets(ApuTestSingles + "1-len_ctr.nes");

    [NesrefFact(ApuTestSingles + "2-len_table.nes")]
    public void ApuTest_2_LenTable() => RunWithResets(ApuTestSingles + "2-len_table.nes");

    [NesrefFact(ApuTestSingles + "3-irq_flag.nes")]
    public void ApuTest_3_IrqFlag() => RunWithResets(ApuTestSingles + "3-irq_flag.nes");

    [NesrefFact(ApuTestSingles + "4-jitter.nes")]
    public void ApuTest_4_Jitter() => RunWithResets(ApuTestSingles + "4-jitter.nes");

    [NesrefFact(ApuTestSingles + "5-len_timing.nes")]
    public void ApuTest_5_LenTiming() => RunWithResets(ApuTestSingles + "5-len_timing.nes");

    [NesrefFact(ApuTestSingles + "6-irq_flag_timing.nes")]
    public void ApuTest_6_IrqFlagTiming() => RunWithResets(ApuTestSingles + "6-irq_flag_timing.nes");

    [NesrefFact(ApuTestSingles + "7-dmc_basics.nes")]
    public void ApuTest_7_DmcBasics() => RunWithResets(ApuTestSingles + "7-dmc_basics.nes");

    [NesrefFact(ApuTestSingles + "8-dmc_rates.nes")]
    public void ApuTest_8_DmcRates() => RunWithResets(ApuTestSingles + "8-dmc_rates.nes");

    [NesrefFact(ApuReset + "4015_cleared.nes")]
    public void ApuReset_4015_Cleared() => RunWithResets(ApuReset + "4015_cleared.nes");

    [NesrefFact(ApuReset + "4017_timing.nes")]
    public void ApuReset_4017_Timing() => RunWithResets(ApuReset + "4017_timing.nes");

    [NesrefFact(ApuReset + "4017_written.nes")]
    public void ApuReset_4017_Written() => RunWithResets(ApuReset + "4017_written.nes");

    [NesrefFact(ApuReset + "irq_flag_cleared.nes")]
    public void ApuReset_IrqFlagCleared() => RunWithResets(ApuReset + "irq_flag_cleared.nes");

    [NesrefFact(ApuReset + "len_ctrs_enabled.nes")]
    public void ApuReset_LenCtrsEnabled() => RunWithResets(ApuReset + "len_ctrs_enabled.nes");

    [NesrefFact(ApuReset + "works_immediately.nes")]
    public void ApuReset_WorksImmediately() => RunWithResets(ApuReset + "works_immediately.nes");

    // apu_mixer: manual (ręczne). The ROMs play a tone and cancel it with the DMC DAC; the result is judged by listening
    // ("near silence between the beeps"), there is no status byte, and all four use the DMC DAC.
    [NesrefFact(ApuMixer + "dmc.nes", Skip = "manual (ręczne): judged by ear, no status byte")]
    public void ApuMixer_Dmc() => Assert.NotNull(Create(ApuMixer + "dmc.nes"));

    [NesrefFact(ApuMixer + "noise.nes", Skip = "manual (ręczne): judged by ear, no status byte")]
    public void ApuMixer_Noise() => Assert.NotNull(Create(ApuMixer + "noise.nes"));

    [NesrefFact(ApuMixer + "square.nes", Skip = "manual (ręczne): judged by ear, no status byte")]
    public void ApuMixer_Square() => Assert.NotNull(Create(ApuMixer + "square.nes"));

    [NesrefFact(ApuMixer + "triangle.nes", Skip = "manual (ręczne): judged by ear, no status byte")]
    public void ApuMixer_Triangle() => Assert.NotNull(Create(ApuMixer + "triangle.nes"));

    private static NesProfile PalProfile => NesProfile.All.Single(p => p.Id == "nes-pal");

    private static NesMachine Create(string relativePath, NesProfile? profile = null) =>
        NesMachine.Create(profile ?? NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve(relativePath)));

    /// <summary>The 2005 ROM protocol on any profile: ends in a jump to itself with the result byte set and NMI off.</summary>
    private static void AssertSelfJumpRomPasses(string relativePath, NesProfile profile, int resultAddress)
    {
        var machine = Create(relativePath, profile);
        var bus = machine.Bus;
        long limit = BlarggRunner.EmulatedSeconds * profile.Timing.MasterClockHz;
        while (bus.MasterClock < limit)
        {
            ushort pc = (ushort)machine.Cpu.ProgramCounter;
            if (bus.Peek(pc) == 0x4C && bus.Peek((ushort)(pc + 1)) == (byte)pc && bus.Peek((ushort)(pc + 2)) == (byte)(pc >> 8)
                && bus.Ram[resultAddress] != 0 && !bus.Ppu.NmiEnabled)
            {
                Assert.True(bus.Ram[resultAddress] == 1, $"{relativePath} ({profile.Id}): result {bus.Ram[resultAddress]} (1 = passed).");
                return;
            }

            machine.Cpu.Step();
        }

        Assert.Fail($"{relativePath} ({profile.Id}): no final self-jump within {BlarggRunner.EmulatedSeconds} s emulated (result byte {bus.Ram[resultAddress]}).");
    }

    /// <summary>The $6000 protocol with the reset button, see <see cref="BlarggRunner.RunWithResets"/>; a timeout fails.</summary>
    private static void RunWithResets(string relativePath) => BlarggRunner.AssertPassesWithResets(relativePath);
}
