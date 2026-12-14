using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// The ZX81 memory profiles. The ROM's boot RAM-CHECK (ROM 0x03CB, entered with BC = 0x7FFF) fills
/// 0x4000-0x7FFF with 0x02 and then walks up decrementing each byte twice until one stops reading
/// back: 0x4400 on the 1 KB machine (the alias runs out), 0x8000 with the 16 KB pack (the walk hits
/// the unpopulated hole past the pack's decode) and — because the fill loop covers only the first
/// 16 KB — the ROM itself never sizes past 0x8000, so the Memopak-class 56 KB span boots like the
/// pack's and serves the software that pokes beyond 0x8000 directly. RAMTOP lands in the system
/// variable at 0x4004 (the ROM's LD (0x4004),HL at 0x03E2).
/// </summary>
public sealed class Zx81RamProfileTests
{
    [Fact]
    public void Create_RejectsUnknownRamSizes()
    {
        Assert.Throws<ArgumentException>(() => Zx81Machine.Create(Zx81TestMachine.MakeRom(), 2048));
        Assert.Throws<ArgumentException>(() => Zx81Machine.Create(Zx81TestMachine.MakeRom(), 32768));
        Assert.Throws<ArgumentNullException>(() => Zx81Machine.Create(null!));
    }

    [Fact]
    public void OneK_MirrorsAcrossTheWholeUpperSpace()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        Assert.Equal(Zx81Bus.RamSize, bus.RamBytes);

        bus.Write(0xFFFF, 0xA5); // the topmost mirror...
        Assert.Equal(0xA5, bus.Read(0x4000 | 0x3FF)); // ...is the same physical kilobyte
        Assert.Equal(0xA5, bus.Read(0x8000 | 0x3FF));
    }

    [Fact]
    public void SixteenK_IsRealBelowAnUnpopulatedHole()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom(), Zx81Bus.Ram16K);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        Assert.Equal(Zx81Bus.Ram16K, bus.RamBytes);

        bus.Write(0x4000, 0x22);
        bus.Write(0x7FFF, 0x11);
        Assert.Equal(0x11, bus.Read(0x7FFF)); // the top physical byte
        Assert.Equal(0x22, bus.Read(0x4000));
        // Past 0x8000 the pack's decode ends: reads float high and writes land nowhere.
        Assert.Equal(0xFF, bus.Read(0x8000));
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
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom(), Zx81Bus.Ram16K);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Write(0x4000, 0x26); // bit 6 clear: display data

        bus.BeforeOpcodeFetch(0xC000); // the fetch window the ROM's display routine lands in
        Assert.Equal(1, bus.Ula.VideoBytesProcessed);
        Assert.Equal(0xFF, bus.Read(0xC000)); // data reads see the hole, not the substituted byte
        Assert.Equal(0, bus.Read(0x4000)); // the canonical slot holds the NOP during the fetch
        bus.AfterOpcodeFetch(0xC000);
        Assert.Equal(0x26, bus.Read(0x4000)); // canonical byte restored
        Assert.Equal(0xFF, bus.Read(0xC000)); // the hole never held the display byte at all
    }

    [Fact]
    public void FiftySixK_CoversTheWholeSpan_WithoutMirroring()
    {
        // The Memopak-class pack: 0x4000-0xFFFF fully populated, no mirroring anywhere.
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom(), Zx81Bus.Ram56K);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        Assert.Equal(Zx81Bus.Ram56K, bus.RamBytes);

        bus.Write(0x4000, 0x22);
        bus.Write(0xFFFF, 0x11);
        Assert.Equal(0x22, bus.Read(0x4000));
        Assert.Equal(0x11, bus.Read(0xFFFF));
        bus.Write(0x8000, 0x33);
        Assert.Equal(0x33, bus.Read(0x8000));
        Assert.Equal(0x22, bus.Read(0x4000)); // 0x8000 is its own byte, not a mirror
    }

    [Fact]
    public void Profiles_KeepRomAndTheHoleBelowRam()
    {
        byte[] rom = Zx81TestMachine.MakeRom();
        foreach (int ramBytes in new[] { Zx81Bus.RamSize, Zx81Bus.Ram16K, Zx81Bus.Ram56K })
        {
            BuiltMachine built = Zx81Machine.Create(rom, ramBytes);
            Zx81Bus bus = Zx81TestMachine.Bus(built);
            Assert.Equal(rom[0x1234], bus.Read(0x1234)); // the ROM is untouched
            Assert.Equal(0xFF, bus.Read(0x3FFF)); // the 0x2000-0x3FFF hole floats high
        }
    }

    [LocalZx81Fact]
    public void RealRom_RamCheck_DiscoversThePack()
    {
        // The ROM's own RAM-CHECK leaves SP just under the discovered RAM end: ~0x4400 on the 1 KB
        // machine, ~0x8000 with the pack (the walk stops on the unpopulated hole past the pack's
        // decode, or on the fresh zeroed RAM of the Memopak span). Read it once the boot settles
        // into the editor's idle loop — the 16 KB walk takes roughly 25 frames at 3.25 MHz.
        byte[] rom = File.ReadAllBytes(LocalZx81Rom.Find()!);
        BuiltMachine oneK = Zx81Machine.Create(rom);
        BuiltMachine sixteenK = Zx81Machine.Create(rom, Zx81Bus.Ram16K);
        BuiltMachine fiftySixK = Zx81Machine.Create(rom, Zx81Bus.Ram56K);

        _ = oneK.Machine.Run(Zx81Machine.FrameCycles * 40, CancellationToken.None);
        _ = sixteenK.Machine.Run(Zx81Machine.FrameCycles * 40, CancellationToken.None);
        _ = fiftySixK.Machine.Run(Zx81Machine.FrameCycles * 40, CancellationToken.None);

        uint spOneK = (uint)Zx81TestMachine.Cpu(oneK).GetRegister("SP");
        uint spSixteenK = (uint)Zx81TestMachine.Cpu(sixteenK).GetRegister("SP");
        uint spFiftySixK = (uint)Zx81TestMachine.Cpu(fiftySixK).GetRegister("SP");

        Assert.InRange(spOneK, 0x43F0u, 0x4400u);
        // The editor keeps pushing below RAMTOP, so the SP floats under it rather than at it.
        Assert.InRange(spSixteenK, 0x7FC0u, 0x8000u);
        Assert.InRange(spFiftySixK, 0x7FC0u, 0x8000u);
    }

    [LocalZx81Fact]
    public void RealRom_SixteenK_StillBootsAndRenders()
    {
        BuiltMachine built = Zx81Machine.Create(File.ReadAllBytes(LocalZx81Rom.Find()!), Zx81Bus.Ram16K);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bool everNmi = false;

        for (int frame = 0; frame < 40; frame++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
            everNmi |= bus.Ula.NmiEnabled;
        }

        Assert.True(bus.Ula.VideoBytesProcessed > 0, $"video bytes: {bus.Ula.VideoBytesProcessed}");
        Assert.True(everNmi, "the NMI generator (border tier) never came on");
    }
}
