using System.Text;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Prawdziwy BIOS (GLaBIOS 8 KiB z roms/ibm-pc-5150, bez dyskietki) przechodzi POST i wypisuje ekran.</summary>
public sealed class PcRealBiosTests(ITestOutputHelper output)
{
    private const string GlaBios = "ibm-pc-5150-glabios.rom";
    private const long MaxCycles = 300_000_000;

    [LocalRomFact(GlaBios)]
    public void Boot_ShouldRunPostAndReportNoDisk()
    {
        var image = File.ReadAllBytes(LocalRoms.Find(GlaBios)!);
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, image);
        var cpu = Assert.IsType<Cpu8086>(built.Machine.Cpu);
        var video = (PcVideo)built.Devices["video"];

        built.Machine.Run(1, CancellationToken.None);
        cpu.ProgramCounter.Should().BeInRange(0xFE000u, 0xFFFFFu);

        var screen = string.Empty;
        while (built.Machine.TotalCpuCycles < MaxCycles)
        {
            built.Machine.Run(5_000_000, CancellationToken.None);
            screen = ScreenText(video);
            if (screen.Contains("Disk Boot Fail", StringComparison.Ordinal)) break;
        }
        output.WriteLine(screen);

        screen.Should().Contain("GLaBIOS");
        screen.Should().Contain("640 KB OK");
        screen.Should().Contain("Video  [ CGA ]");
        screen.Should().Contain("Disk Boot Fail");
    }

    private static string ScreenText(PcVideo video)
    {
        var builder = new StringBuilder();
        var cells = video.TextCells;
        for (var row = 0; row < PcVideo.Rows; row++)
        {
            for (var column = 0; column < PcVideo.Columns; column++)
            {
                var value = cells[row * PcVideo.Columns + column];
                builder.Append(value is >= 0x20 and < 0x7F ? (char)value : ' ');
            }
            builder.Append('\n');
        }
        return builder.ToString();
    }
}
