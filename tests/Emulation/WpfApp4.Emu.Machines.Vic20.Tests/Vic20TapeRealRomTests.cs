using WpfApp4.Emu.Machines.Vic20;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20TapeRealRomTests
{
    [Vic20RomFact]
    public void RealKernalTapeSaveRewindLoadRoundTripsProgram()
    {
        var roms = Vic20MachineTests.RomDirectory()!;
        var built = Vic20Machine.Create(new Vic20RomSet(
            File.ReadAllBytes(Path.Combine(roms, "vic20-basic.901486-01.bin")),
            File.ReadAllBytes(Path.Combine(roms, "vic20-kernal.901486-07.bin")),
            File.ReadAllBytes(Path.Combine(roms, "vic20-characters.901460-03.bin"))));
        var bus = (Vic20Bus)built.Devices["bus"];
        TapeRealRomTestSupport.RoundTrip(built.Machine, built.Devices, bus.Read, (start, data) => bus.LoadRam(start, data), 0x1001,
            "PRESS RECORD", "PRESS PLAY");
    }
}
