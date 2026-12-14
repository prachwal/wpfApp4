using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// Boots the real ZX80 ROM (not committed — supplied by the user, see
/// <c>scripts/rom-readiness.py</c>). Skips itself when the ROM file is not on disk instead of
/// failing. Adapted from the source machine's <c>Zx80RomBootTests</c>: a working display routine
/// settles into a small keyboard-scan/refresh loop, ends every line with a real HALT (0x76), and
/// decodes display bytes through the M1 fetch observer.
/// </summary>
public sealed class Zx80RomBootTests
{
    private static BuiltMachine CreateMachine() =>
        Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!));

    [LocalZx80Fact]
    public void RealRom_HasExpectedSize() => Assert.Equal(4096, File.ReadAllBytes(LocalZx80Rom.Find()!).Length);

    [LocalZx80Fact]
    public void RealRom_StartsExecutionInsideRom()
    {
        BuiltMachine built = CreateMachine();
        _ = built.Machine.Run(10_000, CancellationToken.None);

        Assert.True(built.Machine.Cpu.ProgramCounter < 0x1000, "the ROM's own setup code should still be running this early");
    }

    [LocalZx80Fact]
    public void RealRom_BootToDisplay_DecodesVideoBytes()
    {
        BuiltMachine built = CreateMachine();
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        // The ROM's boot fills the whole 0x4000-0x7FFF RAM map downward (LD (HL),0x01 / DEC HL /
        // CP H at 0x0261), ~16k iterations ≈ 530k T-states ≈ 8 frames of 65k — measured on this
        // port and on the source machine (the ZX80's boot simply takes that long). The display
        // routine starts right after: the ROM sets I=0x0E (its glyph page), SP=0x43F8, and begins
        // executing the D-FILE from the 0x8000+ mirror (D_FILE has bit 7 set ≈ 0xC028), which is
        // what the ULA decodes. So the video assertion budgets the fill plus a few display frames.
        for (int frame = 0; frame < 12; frame++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        }

        Assert.True(bus.Ula.VideoBytesProcessed > 0, $"video bytes: {bus.Ula.VideoBytesProcessed}");
        Assert.True(bus.Ula.FlushCount > 0, $"flushes: {bus.Ula.FlushCount}");
        Assert.Equal(0x0E, Zx80TestMachine.Cpu(built).GetRegister("I")); // the ROM's own glyph page
    }

    [LocalZx80Fact]
    public void RealRom_ReachesHaltAtLeastOnce()
    {
        BuiltMachine built = CreateMachine();
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        bool everHalted = false;

        for (int i = 0; i < 400 && !everHalted; i++)
        {
            _ = built.Machine.Run(50_000, CancellationToken.None);
            everHalted |= built.Machine.Cpu.Halted;
        }

        Assert.True(everHalted,
            "the display routine ends each line with a real HALT (the ZX80 newline byte 0x76) — " +
            "reaching it means the bit-6/RAM-mirror mechanism in Zx80Bus is actually working");
    }

    [LocalZx80Fact]
    public void RealRom_SettlesIntoABoundedIdleLoop()
    {
        BuiltMachine built = CreateMachine();
        var distinctPc = new HashSet<uint>();

        // 20,000,000 cycles — long enough that an unbounded NOP-slide through open memory would
        // visit thousands of distinct addresses; a real idle loop stays tiny.
        for (int i = 0; i < 400; i++)
        {
            _ = built.Machine.Run(50_000, CancellationToken.None);
            distinctPc.Add(built.Machine.Cpu.ProgramCounter);
        }

        Assert.True(distinctPc.Count < 200,
            $"a working display routine settles into a small keyboard-scan/refresh loop; " +
            $"this one visited {distinctPc.Count} distinct PCs");
    }
}
