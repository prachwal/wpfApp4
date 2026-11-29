using WpfApp4.Emu.Machines.Plus4;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Plus4TapeRealRomTests
{
    [Plus4RomFact]
    public void RealKernalTapeSaveRewindLoadRoundTripsProgram()
    {
        var roms = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(new Plus4RomSet(
            File.ReadAllBytes(Path.Combine(roms, "plus4-basic.318006-01.bin")),
            File.ReadAllBytes(Path.Combine(roms, "plus4-kernal.318005-05.bin"))));
        var bus = (Plus4Bus)built.Devices["bus"];
        TapeRealRomTestSupport.RoundTrip(built.Machine, built.Devices, bus.Read, (start, data) => bus.LoadRam(start, data), 0x1001,
            "PRESS PLAY & RECORD", "PRESS PLAY");
    }
}
