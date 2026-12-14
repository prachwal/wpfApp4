using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// The ZX80 memory profiles: 1 KB (the unexpanded machine, mirrored across 0x4000-0xFFFF) and the
/// 16 KB RAM pack (0x4000-0x7FFF real; 0x8000-0xFFFF is outside the pack's decode — reads float to
/// 0xFF and writes land nowhere). The ROM's display setup does <c>SET 7,H</c> on the D-FILE pointer
/// (ROM 0x019C-0x019F), so the display routine fetches the display file through the 0xC000+ mirror
/// at every RAM size — a fetch the ULA serves from the same-offset real RAM, not through the RAM's
/// own decoding, while ordinary data reads past 0x8000 see the hole. The boot RAM-CHECK (fill
/// 0x4000-0x7FFF with 0x01, then walk up decrementing until a byte stops reading back; the SP it
/// leaves behind is the RAMTOP) discovers the size on its own.
/// </summary>
public sealed class Zx80RamProfileTests
{
    [Fact]
    public void Create_RejectsUnknownRamSizes()
    {
        Assert.Throws<ArgumentException>(() => Zx80Machine.Create(Zx80TestMachine.MakeRom(), 2048));
        Assert.Throws<ArgumentException>(() => Zx80Machine.Create(Zx80TestMachine.MakeRom(), 49152));
        Assert.Throws<ArgumentNullException>(() => Zx80Machine.Create(null!));
    }

    [Fact]
    public void OneK_MirrorsAcrossTheWholeUpperSpace()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        Assert.Equal(Zx80Bus.RamSize, bus.RamBytes);

        bus.Write(0xFFFF, 0xA5); // the topmost mirror...
        Assert.Equal(0xA5, bus.Read(0x4000 | 0x3FF)); // ...is the same physical kilobyte
        Assert.Equal(0xA5, bus.Read(0x8000 | 0x3FF));
        Assert.Equal(0xFF, bus.Read(0x4000 - 1)); // nothing below the RAM start
    }

    [Fact]
    public void SixteenK_IsRealBelowAnUnpopulatedHole()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom(), Zx80Bus.Ram16K);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        Assert.Equal(Zx80Bus.Ram16K, bus.RamBytes);

        bus.Write(0x7FFF, 0x11); // the top physical byte
        bus.Write(0x4000, 0x22); // the bottom one
        Assert.Equal(0x11, bus.Read(0x7FFF));
        Assert.Equal(0x22, bus.Read(0x4000));
        // Past 0x8000 the pack's decode ends: reads float high and writes land nowhere.
        Assert.Equal(0xFF, bus.Read(0x8000));
        Assert.Equal(0xFF, bus.Read(0xBFFF));
        Assert.Equal(0xFF, bus.Read(0xFFFF));
        bus.Write(0x8000, 0x33);
        bus.Write(0xFFFF, 0x44);
        Assert.Equal(0xFF, bus.Read(0x8000));
        Assert.Equal(0xFF, bus.Read(0xFFFF));
        Assert.Equal(0x22, bus.Read(0x4000)); // the hole writes did not alias down onto the pack
    }

    [Fact]
    public void SixteenK_DisplayTrick_ReadsThroughTheMirror()
    {
        // The display routine fetches the D-FILE through the 0xC000+ mirror (SET 7,H on 0x40xx):
        // the ULA serves the display byte from the real RAM on the M1 fetch, while ordinary data
        // reads past 0x8000 keep seeing the unpopulated hole.
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom(), Zx80Bus.Ram16K);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        bus.Write(0x4000, 0x26); // bit 6 clear: display data

        bus.BeforeOpcodeFetch(0xC000); // the fetch window the ROM's display routine lands in
        Assert.Equal(1, bus.Ula.VideoBytesProcessed);
        Assert.Equal(0xFF, bus.Read(0xC000)); // data reads see the hole, not the substituted byte
        Assert.Equal(0, bus.Read(0x4000)); // the canonical slot holds the NOP during the fetch
        bus.AfterOpcodeFetch(0xC000);
        Assert.Equal(0x26, bus.Read(0x4000)); // canonical byte restored
        Assert.Equal(0xFF, bus.Read(0xC000)); // the hole never held the display byte at all
    }

    [LocalZx80Fact]
    public void RealRom_RamCheck_BootsWithHigherRamTopOnThePack()
    {
        // The ROM's own RAM-CHECK leaves SP at the end of the discovered RAM: ~0x4400 on the 1 KB
        // machine (the walk runs out of aliases just above the kilobyte), ~0x8000 with the pack
        // (the walk stops on the unpopulated hole). The 16 KB walk takes roughly twice as many
        // frames, so both machines run well past the slower boot before the SP is read.
        BuiltMachine oneK = Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!));
        BuiltMachine sixteenK = Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!), Zx80Bus.Ram16K);

        _ = oneK.Machine.Run(Zx80Machine.FrameCycles * 25, CancellationToken.None);
        _ = sixteenK.Machine.Run(Zx80Machine.FrameCycles * 25, CancellationToken.None);

        uint spOneK = (uint)Zx80TestMachine.Cpu(oneK).GetRegister("SP");
        uint spSixteenK = (uint)Zx80TestMachine.Cpu(sixteenK).GetRegister("SP");
        Assert.InRange(spOneK, 0x43F0u, 0x4400u);
        Assert.InRange(spSixteenK, 0x7FF0u, 0x8000u);
    }

    [LocalZx80Fact]
    public void RealRom_SixteenK_StillRendersThroughTheMirror()
    {
        BuiltMachine built = Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!), Zx80Bus.Ram16K);
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        for (int frame = 0; frame < 20; frame++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        }

        Assert.True(bus.Ula.VideoBytesProcessed > 0, $"video bytes: {bus.Ula.VideoBytesProcessed}");
    }
}
