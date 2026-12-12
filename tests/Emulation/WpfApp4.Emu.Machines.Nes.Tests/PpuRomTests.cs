using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// Test ROMs for the PPU memory interface, palette and read buffer (task 6). The 2005 blargg ROMs report in zero page ($F0 here, $F8 in vbl_nmi_timing)
/// (1 = passed) and then sit in a jump to themselves; the newer ones (ppu_open_bus, ppu_read_buffer) report through $6000.
/// ROMs live outside the repo in NESREF_DIR and the tests skip when they are missing.
/// </summary>
public sealed class PpuRomTests
{
    private const string Blargg = "nes-test-roms/blargg_ppu_tests_2005.09.15b/";
    private const int ResultAddress = 0xF0; // `result` of the devcart prefix of these ROMs (found by running them)

    [NesrefFact(Blargg + "palette_ram.nes")]
    public void Blargg_PaletteRam() => BlarggRunner.AssertTimingRomPasses(Blargg + "palette_ram.nes", ResultAddress);

    [NesrefFact(Blargg + "vram_access.nes")]
    public void Blargg_VramAccess() => BlarggRunner.AssertTimingRomPasses(Blargg + "vram_access.nes", ResultAddress);

    [NesrefFact(Blargg + "vbl_clear_time.nes")]
    public void Blargg_VblClearTime() => BlarggRunner.AssertTimingRomPasses(Blargg + "vbl_clear_time.nes", ResultAddress);

    /// <summary>Tests 2-5 (OAM read, write, increment, the $E3 mask) pass; 6-8 need the $4014 DMA of task 9.</summary>
    [NesrefFact(Blargg + "sprite_ram.nes", Skip = "needs OAM DMA ($4014, task 9): tests 6-8 copy a page with it")]
    public void Blargg_SpriteRam() => BlarggRunner.AssertTimingRomPasses(Blargg + "sprite_ram.nes", ResultAddress);

    [NesrefFact("nes-test-roms/ppu_open_bus/ppu_open_bus.nes")]
    public void PpuOpenBus() => BlarggRunner.AssertPasses("nes-test-roms/ppu_open_bus/ppu_open_bus.nes");

    [NesrefFact("nes-test-roms/ppu_read_buffer/test_ppu_read_buffer.nes")]
    // The readme says about 20 s of emulated time; the default 10 s budget ends the run early (status -1).
    public void PpuReadBuffer() => BlarggRunner.AssertPasses("nes-test-roms/ppu_read_buffer/test_ppu_read_buffer.nes", 30);

    [NesrefFact("nes-test-roms/scrolltest/scroll.nes", Skip = "mapper 1 (MMC1) arrives in stage 2; a visual split-scroll demo without a status byte")]
    public void ScrollTest() => Assert.NotNull(NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve("nes-test-roms/scrolltest/scroll.nes"))));
}
