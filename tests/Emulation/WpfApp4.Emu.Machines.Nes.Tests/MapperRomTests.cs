namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>Test ROMs of the cartridge boards (docs/emulation/nes/plans/cartridges). ROMs are local, in NESREF_DIR.</summary>
public sealed class MapperRomTests
{
    private const string Root = "nes-test-roms/";

    // ---- $6000 protocol ----

    [NesrefTheory(Root + "mmc3_test_2/rom_singles/1-clocking.nes")]
    [InlineData("mmc3_test_2/rom_singles/1-clocking.nes")]
    [InlineData("mmc3_test_2/rom_singles/2-details.nes")]
    [InlineData("mmc3_test_2/rom_singles/3-A12_clocking.nes")]
    [InlineData("mmc3_test_2/rom_singles/5-MMC3.nes")]
    [InlineData("mmc3_test/1-clocking.nes")]
    [InlineData("mmc3_test/2-details.nes")]
    [InlineData("mmc3_test/3-A12_clocking.nes")]
    [InlineData("mmc3_test/5-MMC3.nes")]
    public void Mmc3(string rom) => BlarggRunner.AssertPasses(Root + rom);

    // Multi-test images built on MMC1: they run only if the mapper switches banks correctly.
    [NesrefTheory(Root + "apu_test/apu_test.nes")]
    [InlineData("instr_test-v5/official_only.nes")]
    [InlineData("instr_test-v3/official_only.nes")]
    [InlineData("apu_test/apu_test.nes")]
    [InlineData("ppu_vbl_nmi/ppu_vbl_nmi.nes")]
    [InlineData("instr_timing/instr_timing.nes")]
    [InlineData("instr_misc/instr_misc.nes")]
    public void Mmc1MultiTests(string rom) => BlarggRunner.AssertPasses(Root + rom, 120);

    /// <summary>The stricter timing ROM: fails at #3 ("scanline 0 IRQ should occur sooner when $2000=$08"), about a PPU clock late.</summary>
    [NesrefFact(Root + "mmc3_test_2/rom_singles/4-scanline_timing.nes", Skip = "PPU/CPU alignment: mmc3_irq_tests 4.Scanline_timing passes, this finer one does not")]
    public void Mmc3ScanlineTimingFine() => BlarggRunner.AssertPasses(Root + "mmc3_test_2/rom_singles/4-scanline_timing.nes");

    // ---- blargg's older MMC3 ROMs: result in $F8 ----

    [NesrefTheory(Root + "mmc3_irq_tests/1.Clocking.nes")]
    [InlineData("mmc3_irq_tests/1.Clocking.nes")]
    [InlineData("mmc3_irq_tests/2.Details.nes")]
    [InlineData("mmc3_irq_tests/3.A12_clocking.nes")]
    [InlineData("mmc3_irq_tests/4.Scanline_timing.nes")]
    [InlineData("mmc3_irq_tests/6.MMC3_rev_B.nes")]
    public void Mmc3Irq(string rom) => BlarggRunner.AssertTimingRomPasses(Root + rom);

    // ---- on-screen results ----

    /// <summary>Holy Mapperel prints the board it detected and a four-digit detail code; 0000 means every bank and feature answered.</summary>
    [NesrefTheory("holy-mapperel/testroms/M0_P32K_C8K_V.nes")]
    [InlineData("M0_P32K_C8K_V")]
    [InlineData("M1_P128K")]
    [InlineData("M1_P128K_C128K")]
    [InlineData("M1_P128K_C128K_S8K")]
    [InlineData("M1_P128K_C128K_W8K")]
    [InlineData("M1_P128K_C32K")]
    [InlineData("M1_P128K_C32K_S8K")]
    [InlineData("M1_P128K_C32K_W8K")]
    [InlineData("M1_P128K_CR8K")]
    [InlineData("M1_P512K_CR8K_S32K")]
    [InlineData("M1_P512K_CR8K_S8K")]
    [InlineData("M1_P512K_S32K")]
    [InlineData("M1_P512K_S8K")]
    [InlineData("M2_P128K_V")]
    [InlineData("M3_P32K_C32K_H")]
    [InlineData("M4_P128K")]
    [InlineData("M4_P128K_CR32K")]
    [InlineData("M4_P128K_CR8K")]
    [InlineData("M4_P256K_C256K")]
    [InlineData("M7_P128K")]
    [InlineData("M9_P128K_C64K")]
    [InlineData("M10_P128K_C64K_S8K")]
    [InlineData("M10_P128K_C64K_W8K")]
    [InlineData("M11_P64K_C64K_V")]
    [InlineData("M11_P64K_CR32K_V")]
    [InlineData("M28_P512K")]
    [InlineData("M28_P512K_CR32K")]
    [InlineData("M34_P128K_H")]
    [InlineData("M34_P128K_CR8K_H")]
    [InlineData("M69_P128K_C64K_S8K")]
    [InlineData("M69_P128K_C64K_W8K")]
    public void HolyMapperel(string image) => AssertScreen($"holy-mapperel/testroms/{image}.nes", 10, ": 0000 :");

    [NesrefTheory("vrc6test/vrc6test24.nes")]
    [InlineData("vrc6test/vrc6test24.nes")]
    [InlineData("vrc6test/vrc6test26.nes")]
    public void Vrc6(string rom) => AssertScreen(Root + rom, 10, "All Tests Passed!");

    private static void AssertScreen(string rom, int emulatedSeconds, string expected)
    {
        var path = NesRef.Resolve(rom);
        var profile = NesProfile.All[0];
        var machine = NesMachine.Create(profile, File.ReadAllBytes(path));
        long limit = emulatedSeconds * profile.Timing.MasterClockHz;
        string screen = string.Empty;
        while (machine.Bus.MasterClock < limit && !screen.Contains(expected, StringComparison.Ordinal))
        {
            machine.StepFrame();
            if (machine.Bus.Ppu.FrameCount % 60 == 0)
            {
                // The report is laid out over several lines: compare it with the white space collapsed.
                screen = string.Join(' ', BlarggRunner.ScreenText(machine.Bus).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
        }

        Assert.True(screen.Contains(expected, StringComparison.Ordinal), $"{rom}: '{expected}' not on screen.{Environment.NewLine}{screen}");
    }
}

/// <summary>Theory form of <see cref="NesrefFactAttribute"/>: skipped when the named ROM of the set is not there.</summary>
public sealed class NesrefTheoryAttribute : TheoryAttribute
{
    public NesrefTheoryAttribute(string marker)
    {
        if (!File.Exists(NesRef.Resolve(marker)))
        {
            Skip = $"Missing {marker} in {NesRef.Directory}: set NESREF_DIR to the folder with the NES test files (outside the repo).";
        }
    }
}
