using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// Boots the real ZX81 ROM (not committed — supplied by the user, see
/// <c>scripts/rom-readiness.py</c>). Skips itself when the ROM file is not on disk instead of
/// failing. Adapted from the source machine's <c>Zx81RomBootTests</c>: a working boot settles into
/// a small keyboard-scan/display loop, enables the NMI generator (an OUT with address bit 0 clear),
/// and decodes display bytes through the M1 fetch observer — the whole two-tier mechanism
/// (NMI border → R-wrap INT) end to end, not just one half of it.
/// </summary>
public sealed class Zx81RomBootTests
{
    private static BuiltMachine CreateMachine() =>
        Zx81Machine.Create(File.ReadAllBytes(LocalZx81Rom.Find()!));

    [LocalZx81Fact]
    public void RealRom_HasExpectedSize() => Assert.Equal(8192, File.ReadAllBytes(LocalZx81Rom.Find()!).Length);

    [LocalZx81Fact]
    public void RealRom_StartsExecutionInsideRom()
    {
        BuiltMachine built = CreateMachine();
        _ = built.Machine.Run(10_000, CancellationToken.None);

        Assert.True(built.Machine.Cpu.ProgramCounter < 0x2000, "the ROM's own setup code should still be running this early");
    }

    [LocalZx81Fact]
    public void RealRom_WithinTheBootWindow_DecodesVideoBytes()
    {
        // The ZX81 ROM boots slower than the ZX80's: RAM-CHECK plus system init take ~10 frames
        // (~0.6M cycles) before the display routine starts (measured against the real ROM — video
        // bytes begin around frame 12, the NMI generator turns on around frame 21). Two frames
        // would assert the wrong thing; a 40-frame window (2.6M cycles ≈ 0.8 s) covers the real
        // boot with margin while still catching a machine that never renders.
        BuiltMachine built = CreateMachine();
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bool everNmi = false;

        for (int frame = 0; frame < 40; frame++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
            everNmi |= bus.Ula.NmiEnabled;
        }

        Assert.True(bus.Ula.VideoBytesProcessed > 0, $"video bytes: {bus.Ula.VideoBytesProcessed}");
        Assert.True(bus.Ula.FlushCount > 0, $"flushes: {bus.Ula.FlushCount}");
        Assert.True(everNmi, "the NMI generator (border tier) never came on");
    }

    [LocalZx81Fact]
    public void RealRom_EventuallyEnablesTheNmiGenerator()
    {
        BuiltMachine built = CreateMachine();
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bool everEnabled = false;

        for (int i = 0; i < 400 && !everEnabled; i++)
        {
            _ = built.Machine.Run(50_000, CancellationToken.None);
            everEnabled |= bus.Ula.NmiEnabled;
        }

        Assert.True(everEnabled,
            "the ROM enables the NMI generator (an OUT with address bit 0 clear) to start the " +
            "border/display-generation sequence — reaching this means Zx81Ports' port decode works, " +
            "not just that the CPU didn't crash");
    }

    [LocalZx81Fact]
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
            $"a working display/keyboard-scan loop settles into a small idle loop; " +
            $"this one visited {distinctPc.Count} distinct PCs");
    }
}
