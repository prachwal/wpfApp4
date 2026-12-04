using System.Text;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>T15 stage 1b: the XT core with the MCGA (PS/2 25/30 settings) runs the real GLaBIOS to its banner and the "no disk" message through the MCGA text window.</summary>
public sealed class McgaBootTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string GlaBios = "ibm-pc-5150-glabios.rom";
    private const long MaxCycles = 500_000_000;

    [LocalRomFact(GlaBios)]
    public void Boot_WithMcga_ShowsTheBannerAndNoDiskMessage()
    {
        var image = File.ReadAllBytes(LocalRoms.Find(GlaBios)!);
        var hardware = new PcHardware(DriveB: false, RamKb: 640, ExactTiming: true, AtCompatibleFdc: true, Floppy35720: true, Coprocessor: true,
            Com1: true, Lpt1: true, McgaAdapter: true);
        var built = PcMachine.Create(new MachineProfile("ps2-xt-mcga", "8086", 8_000_000, [], [], []), image, hardware);
        var mcga = ((PcBus)built.Machine.Bus).Mcga!;

        var screen = string.Empty;
        while (built.Machine.TotalCpuCycles < MaxCycles)
        {
            built.Machine.Run(5_000_000, CancellationToken.None);
            screen = ScreenText(mcga);
            if (screen.Contains("Disk Boot Fail", StringComparison.Ordinal)) break;
        }
        output.WriteLine(screen);

        Assert.Contains("GLaBIOS", screen);
        Assert.Contains("Disk Boot Fail", screen);
        Assert.Equal(McgaMode.Text, mcga.Mode);
    }

    private static string ScreenText(McgaAdapter mcga)
    {
        var builder = new StringBuilder();
        var cells = mcga.TextCells;
        for (var row = 0; row < McgaAdapter.Rows; row++)
        {
            for (var column = 0; column < McgaAdapter.Columns; column++)
            {
                var value = cells[row * McgaAdapter.Columns + column];
                builder.Append(value is >= 0x20 and < 0x7F ? (char)value : ' ');
            }
            builder.Append('\n');
        }
        return builder.ToString();
    }
}
