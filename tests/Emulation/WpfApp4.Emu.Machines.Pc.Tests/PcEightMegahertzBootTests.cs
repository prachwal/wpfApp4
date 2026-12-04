using System.Text;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// T15: the XT core at the PS/2 25/30 settings (8 MHz, AT-compatible 720 KB FDC, no drive B, 8087, CGA) boots the real GLaBIOS to the
/// "no disk" message. The PS/2 presets themselves are refused until MCGA exists (stage 1b), so the core is covered here directly.
/// </summary>
public sealed class PcEightMegahertzBootTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string GlaBios = "ibm-pc-5150-glabios.rom";
    private const long MaxCycles = 500_000_000;

    [LocalRomFact(GlaBios)]
    public void Boot_At8Megahertz_With720KFdcAndCga_ReportsNoDisk()
    {
        var image = File.ReadAllBytes(LocalRoms.Find(GlaBios)!);
        var hardware = new PcHardware(DriveB: false, RamKb: 640, ExactTiming: true, AtCompatibleFdc: true, Floppy35720: true, Coprocessor: true,
            Com1: true, Lpt1: true);
        var built = PcMachine.Create(new MachineProfile("ps2-xt-8mhz", "8086", 8_000_000, [], [], []), image, hardware);
        var video = (PcVideo)built.Devices["video"];

        var screen = string.Empty;
        while (built.Machine.TotalCpuCycles < MaxCycles)
        {
            built.Machine.Run(5_000_000, CancellationToken.None);
            screen = ScreenText(video);
            if (screen.Contains("Disk Boot Fail", StringComparison.Ordinal)) break;
        }
        output.WriteLine(screen);

        Assert.Contains("GLaBIOS", screen);
        Assert.Contains("Video  [ CGA ]", screen);
        Assert.Contains("Disk Boot Fail", screen);
    }

    private static string ScreenText(PcVideo video)
    {
        var builder = new StringBuilder();
        for (var row = 0; row < PcVideo.Rows; row++)
        {
            for (var column = 0; column < PcVideo.Columns; column++)
            {
                var value = video.TextCells[row * PcVideo.Columns + column];
                builder.Append(value is >= 0x20 and < 0x7F ? (char)value : ' ');
            }
            builder.Append('\n');
        }
        return builder.ToString();
    }
}
