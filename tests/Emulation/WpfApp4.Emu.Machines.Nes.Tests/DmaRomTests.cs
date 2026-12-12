using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// DMA test ROMs (blargg): dmc_dma_during_read4 and sprdma_and_dmc_dma print on the screen with the text console of his 2011
/// shell; there is no status byte, so the screen is polled until it shows Passed, Failed or a CRC line (the nametable is read back,
/// tile = ASCII). A ROM that shows no verdict fails after 20 s emulated. dmc_tests only make sound and end in a tone loop.
/// ROMs live outside the repo in NESREF_DIR; the tests skip when they are missing.
/// </summary>
public sealed class DmaRomTests
{
    private const string Read4 = "nes-test-roms/dmc_dma_during_read4/";
    private const string SprDma = "nes-test-roms/sprdma_and_dmc_dma/";
    private const string DmcTests = "nes-test-roms/dmc_tests/";
    private const string ManualAudio = "manual (ręczne): the ROM only makes sound (a tone judged by ear) and sets no result byte or text";

    [NesrefFact(Read4 + "dma_4016_read.nes")]
    public void Dma_4016_Read_Steals_One_Joypad_Bit_Per_Dma()
    {
        string text = RunToEndLoop(Read4 + "dma_4016_read.nes");

        Assert.Contains("08 08 07 08 08", text); // only the third run is hit, by one extra clock
        Assert.Contains("Passed", text);
    }

    [NesrefFact(Read4 + "dma_2007_read.nes")]
    public void Dma_2007_Read_Repeats_The_Read_Two_Or_Three_Times()
    {
        string text = RunToEndLoop(Read4 + "dma_2007_read.nes");

        // 33 44 or 44 55 depending on the CPU-PPU alignment; the ROM prints the CRC of its output.
        Assert.True(text.Contains("159A7A8F") || text.Contains("5E3DF9C4"), text);
    }

    [NesrefFact(Read4 + "dma_2007_write.nes")]
    public void Dma_2007_Write_Is_Not_Affected() => Assert.Contains("Passed", RunToEndLoop(Read4 + "dma_2007_write.nes"));

    [NesrefFact(Read4 + "read_write_2007.nes")]
    public void Read_Write_2007() => Assert.Contains("Passed", RunToEndLoop(Read4 + "read_write_2007.nes"));

    [NesrefFact(Read4 + "double_2007_read.nes", Skip = "PPU, not DMA: two $2007 reads in successive cycles (LDA $20F7,X across a page) fill the read buffer in a hardware-specific way that the PPU model of task 5 does not reproduce (output 33 44 55 66 77 instead of one of the listed variants); fails on Nestopia and Nintendulator too")]
    public void Double_2007_Read() => Assert.Contains("Passed", RunToEndLoop(Read4 + "double_2007_read.nes"));

    [NesrefFact(SprDma + "sprdma_and_dmc_dma.nes")]
    public void Sprdma_And_Dmc_Dma() => Assert.Contains("Passed", RunToEndLoop(SprDma + "sprdma_and_dmc_dma.nes"));

    [NesrefFact(SprDma + "sprdma_and_dmc_dma_512.nes")]
    public void Sprdma_And_Dmc_Dma_512() => Assert.Contains("Passed", RunToEndLoop(SprDma + "sprdma_and_dmc_dma_512.nes"));

    [NesrefFact(DmcTests + "buffer_retained.nes", Skip = ManualAudio)]
    public void DmcTests_BufferRetained() => Assert.NotNull(RunToEndLoop(DmcTests + "buffer_retained.nes"));

    [NesrefFact(DmcTests + "latency.nes", Skip = ManualAudio)]
    public void DmcTests_Latency() => Assert.NotNull(RunToEndLoop(DmcTests + "latency.nes"));

    [NesrefFact(DmcTests + "status.nes", Skip = ManualAudio)]
    public void DmcTests_Status() => Assert.NotNull(RunToEndLoop(DmcTests + "status.nes"));

    [NesrefFact(DmcTests + "status_irq.nes", Skip = ManualAudio)]
    public void DmcTests_StatusIrq() => Assert.NotNull(RunToEndLoop(DmcTests + "status_irq.nes"));

    /// <summary>
    /// The dmc_tests ROMs have no verdict a test can read, but they do run to their final tone loop and use the DMC; this keeps
    /// them from silently breaking (a crash, a stuck DMA loop, no fetches), without judging the sound.
    /// </summary>
    [NesrefFact(DmcTests + "status.nes")]
    public void DmcTests_Status_Runs_To_Its_End_Loop_And_Fetches_Samples()
    {
        var machine = Create(DmcTests + "status.nes");
        RunToSelfJump(machine, DmcTests + "status.nes");

        Assert.True(machine.Bus.Dma.DmcFetches > 0);
    }

    // cpu_dummy_reads uses mapper 3 (CNROM).
    [NesrefFact("nes-test-roms/cpu_dummy_reads/cpu_dummy_reads.nes")]
    public void Cpu_Dummy_Reads() => Assert.Contains("Passed", RunToEndLoop("nes-test-roms/cpu_dummy_reads/cpu_dummy_reads.nes"));

    private static NesMachine Create(string relativePath) =>
        NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve(relativePath)));

    /// <summary>Runs the ROM until its screen shows a verdict (Passed, Failed or a CRC line) and returns the screen text; a timeout fails.</summary>
    private static string RunToEndLoop(string relativePath)
    {
        var machine = Create(relativePath);
        var bus = machine.Bus;
        long limit = 20 * NesRegionTiming.Ntsc.MasterClockHz;
        long nextLook = 0;
        while (bus.MasterClock < limit)
        {
            if (bus.MasterClock >= nextLook)
            {
                nextLook = bus.MasterClock + (NesRegionTiming.Ntsc.MasterClockHz / 4);
                string text = ScreenText(bus);
                if (text.Contains("Passed", StringComparison.Ordinal) || text.Contains("Failed", StringComparison.Ordinal) || HasCrcLine(text))
                {
                    return text;
                }
            }

            machine.Cpu.Step();
        }

        Assert.Fail($"{relativePath}: no verdict on the screen within 20 s emulated.{Environment.NewLine}{ScreenText(bus)}");
        return string.Empty;
    }

    private static bool HasCrcLine(string text) =>
        text.Split('\n').Any(line => line.Trim().Length == 8 && line.Trim().All(Uri.IsHexDigit));

    /// <summary>Runs until the CPU executes a JMP to itself (the ROM is done); a timeout fails.</summary>
    private static void RunToSelfJump(NesMachine machine, string relativePath)
    {
        var bus = machine.Bus;
        long limit = 20 * NesRegionTiming.Ntsc.MasterClockHz;
        while (bus.MasterClock < limit)
        {
            ushort pc = (ushort)machine.Cpu.ProgramCounter;
            if (bus.Peek(pc) == 0x4C && bus.Peek((ushort)(pc + 1)) == (byte)pc && bus.Peek((ushort)(pc + 2)) == (byte)(pc >> 8))
            {
                return;
            }

            machine.Cpu.Step();
        }

        Assert.Fail($"{relativePath}: no final self-jump within 20 s emulated.");
    }

    private static string ScreenText(NesBus bus) => BlarggRunner.ScreenText(bus);
}
