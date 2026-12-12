using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

public sealed class PpuVblNmiRomTests
{
    private const string Singles = "nes-test-roms/ppu_vbl_nmi/rom_singles/";
    private const string Timing = "nes-test-roms/vbl_nmi_timing/";

    [NesrefFact(Singles + "01-vbl_basics.nes")]
    public void PpuVblNmi_01_VblBasics() => BlarggRunner.AssertPasses(Singles + "01-vbl_basics.nes");

    [NesrefFact(Singles + "02-vbl_set_time.nes")]
    public void PpuVblNmi_02_VblSetTime() => BlarggRunner.AssertPasses(Singles + "02-vbl_set_time.nes");

    [NesrefFact(Singles + "03-vbl_clear_time.nes")]
    public void PpuVblNmi_03_VblClearTime() => BlarggRunner.AssertPasses(Singles + "03-vbl_clear_time.nes");

    [NesrefFact(Singles + "04-nmi_control.nes")]
    public void PpuVblNmi_04_NmiControl() => BlarggRunner.AssertPasses(Singles + "04-nmi_control.nes");

    [NesrefFact(Singles + "05-nmi_timing.nes")]
    public void PpuVblNmi_05_NmiTiming() => BlarggRunner.AssertPasses(Singles + "05-nmi_timing.nes");

    [NesrefFact(Singles + "06-suppression.nes")]
    public void PpuVblNmi_06_Suppression() => BlarggRunner.AssertPasses(Singles + "06-suppression.nes");

    [NesrefFact(Singles + "07-nmi_on_timing.nes")]
    public void PpuVblNmi_07_NmiOnTiming() => BlarggRunner.AssertPasses(Singles + "07-nmi_on_timing.nes");

    [NesrefFact(Singles + "08-nmi_off_timing.nes")]
    public void PpuVblNmi_08_NmiOffTiming() => BlarggRunner.AssertPasses(Singles + "08-nmi_off_timing.nes");

    [NesrefFact(Singles + "09-even_odd_frames.nes")]
    public void PpuVblNmi_09_EvenOddFrames() => BlarggRunner.AssertPasses(Singles + "09-even_odd_frames.nes");

    [NesrefFact(Singles + "10-even_odd_timing.nes")]
    public void PpuVblNmi_10_EvenOddTiming() => BlarggRunner.AssertPasses(Singles + "10-even_odd_timing.nes");

    [NesrefFact(Timing + "1.frame_basics.nes")]
    public void VblNmiTiming_1_FrameBasics() => BlarggRunner.AssertTimingRomPasses(Timing + "1.frame_basics.nes");

    [NesrefFact(Timing + "2.vbl_timing.nes")]
    public void VblNmiTiming_2_VblTiming() => BlarggRunner.AssertTimingRomPasses(Timing + "2.vbl_timing.nes");

    [NesrefFact(Timing + "3.even_odd_frames.nes")]
    public void VblNmiTiming_3_EvenOddFrames() => BlarggRunner.AssertTimingRomPasses(Timing + "3.even_odd_frames.nes");

    [NesrefFact(Timing + "4.vbl_clear_timing.nes")]
    public void VblNmiTiming_4_VblClearTiming() => BlarggRunner.AssertTimingRomPasses(Timing + "4.vbl_clear_timing.nes");

    [NesrefFact(Timing + "5.nmi_suppression.nes")]
    public void VblNmiTiming_5_NmiSuppression() => BlarggRunner.AssertTimingRomPasses(Timing + "5.nmi_suppression.nes");

    [NesrefFact(Timing + "6.nmi_disable.nes")]
    public void VblNmiTiming_6_NmiDisable() => BlarggRunner.AssertTimingRomPasses(Timing + "6.nmi_disable.nes");

    [NesrefFact(Timing + "7.nmi_timing.nes")]
    public void VblNmiTiming_7_NmiTiming() => BlarggRunner.AssertTimingRomPasses(Timing + "7.nmi_timing.nes");

    /// <summary>
    /// nmi_sync has no blargg status byte: the demo draws a line with a timed $2001 write, and the write must land on
    /// the same dot every frame (one dot of jitter between even and odd frames is allowed, see its readme). It needs
    /// OAM DMA ($4014) to synchronise (the demo is built as NROM, mapper 0).
    /// </summary>
    [NesrefFact("nes-test-roms/nmi_sync/demo_ntsc.nes")]
    public void NmiSync_Demo_Ntsc_Writes_2001_On_A_Stable_Dot()
    {
        var machine = NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve("nes-test-roms/nmi_sync/demo_ntsc.nes")));
        var bus = machine.Bus;
        var positions = new List<int>();
        long limit = 5 * NesRegionTiming.Ntsc.MasterClockHz;
        while (bus.MasterClock < limit)
        {
            ushort pc = (ushort)machine.Cpu.ProgramCounter;
            if (bus.Peek(pc) == 0x8D && bus.Peek((ushort)(pc + 1)) == 0x01 && bus.Peek((ushort)(pc + 2)) == 0x20
                && machine.Cpu.GetRegister("A") == 0x11 && bus.Ppu.FrameCount > 60)
            {
                positions.Add((bus.Ppu.Scanline * 341) + bus.Ppu.Dot);
            }

            machine.Cpu.Step();
        }

        Assert.NotEmpty(positions);
        Assert.InRange(positions.Max() - positions.Min(), 0, 1);
    }
}
