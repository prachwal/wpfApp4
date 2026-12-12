namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// Test ROMs for sprite evaluation, sprite 0 hit, the overflow flag and OAM access (task 7). The 2005 blargg ROMs keep their result in
/// zero page (1 = passed) and then sit in a jump to themselves; oam_read and oam_stress report through $6000.
/// All 16 blargg 2005 ROMs load their sprites through $4014 (OAM DMA with its 513/514 cycle stall, NesDma); in task 7 they were run
/// against a throwaway $4014 (256 bytes copied, 513 stall cycles) and all 16 passed. ROMs live outside the repo in NESREF_DIR and the tests skip when they are missing.
/// </summary>
public sealed class PpuSpriteRomTests
{
    private const string Hit = "nes-test-roms/sprite_hit_tests_2005.10.05/";
    private const string Overflow = "nes-test-roms/sprite_overflow_tests/";
    private const int ResultAddress = 0xF8; // `result` of the devcart prefix of these ROMs (found by running them)

    [NesrefFact(Hit + "01.basics.nes")]
    public void SpriteHit_01_Basics() => BlarggRunner.AssertTimingRomPasses(Hit + "01.basics.nes", ResultAddress);

    [NesrefFact(Hit + "02.alignment.nes")]
    public void SpriteHit_02_Alignment() => BlarggRunner.AssertTimingRomPasses(Hit + "02.alignment.nes", ResultAddress);

    [NesrefFact(Hit + "03.corners.nes")]
    public void SpriteHit_03_Corners() => BlarggRunner.AssertTimingRomPasses(Hit + "03.corners.nes", ResultAddress);

    [NesrefFact(Hit + "04.flip.nes")]
    public void SpriteHit_04_Flip() => BlarggRunner.AssertTimingRomPasses(Hit + "04.flip.nes", ResultAddress);

    [NesrefFact(Hit + "05.left_clip.nes")]
    public void SpriteHit_05_LeftClip() => BlarggRunner.AssertTimingRomPasses(Hit + "05.left_clip.nes", ResultAddress);

    [NesrefFact(Hit + "06.right_edge.nes")]
    public void SpriteHit_06_RightEdge() => BlarggRunner.AssertTimingRomPasses(Hit + "06.right_edge.nes", ResultAddress);

    [NesrefFact(Hit + "07.screen_bottom.nes")]
    public void SpriteHit_07_ScreenBottom() => BlarggRunner.AssertTimingRomPasses(Hit + "07.screen_bottom.nes", ResultAddress);

    [NesrefFact(Hit + "08.double_height.nes")]
    public void SpriteHit_08_DoubleHeight() => BlarggRunner.AssertTimingRomPasses(Hit + "08.double_height.nes", ResultAddress);

    [NesrefFact(Hit + "09.timing_basics.nes")]
    public void SpriteHit_09_TimingBasics() => BlarggRunner.AssertTimingRomPasses(Hit + "09.timing_basics.nes", ResultAddress);

    [NesrefFact(Hit + "10.timing_order.nes")]
    public void SpriteHit_10_TimingOrder() => BlarggRunner.AssertTimingRomPasses(Hit + "10.timing_order.nes", ResultAddress);

    [NesrefFact(Hit + "11.edge_timing.nes")]
    public void SpriteHit_11_EdgeTiming() => BlarggRunner.AssertTimingRomPasses(Hit + "11.edge_timing.nes", ResultAddress);

    [NesrefFact(Overflow + "1.Basics.nes")]
    public void SpriteOverflow_1_Basics() => BlarggRunner.AssertTimingRomPasses(Overflow + "1.Basics.nes", ResultAddress);

    [NesrefFact(Overflow + "2.Details.nes")]
    public void SpriteOverflow_2_Details() => BlarggRunner.AssertTimingRomPasses(Overflow + "2.Details.nes", ResultAddress);

    [NesrefFact(Overflow + "3.Timing.nes")]
    public void SpriteOverflow_3_Timing() => BlarggRunner.AssertTimingRomPasses(Overflow + "3.Timing.nes", ResultAddress);

    [NesrefFact(Overflow + "4.Obscure.nes")]
    public void SpriteOverflow_4_Obscure() => BlarggRunner.AssertTimingRomPasses(Overflow + "4.Obscure.nes", ResultAddress);

    [NesrefFact(Overflow + "5.Emulator.nes")]
    public void SpriteOverflow_5_Emulator() => BlarggRunner.AssertTimingRomPasses(Overflow + "5.Emulator.nes", ResultAddress);

    [NesrefFact("nes-test-roms/oam_read/oam_read.nes")]
    public void OamRead() => BlarggRunner.AssertPasses("nes-test-roms/oam_read/oam_read.nes");

    /// <summary>Takes about 30 s of emulated time; on hardware it passes for only one of four CPU-PPU alignments at power on.</summary>
    [NesrefFact("nes-test-roms/oam_stress/oam_stress.nes")]
    public void OamStress() => BlarggRunner.AssertPasses("nes-test-roms/oam_stress/oam_stress.nes", 60);
}
