using System.Globalization;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000CrtcTraceFactAttribute : FactAttribute
{
    public X68000CrtcTraceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_X68000_CRTC_TRACE") is null)
            Skip = "Set WPFAPP_X68000_CRTC_TRACE to write a CRTC pin trace.";
    }
}

public sealed class X68000CrtcTraceTests
{
    [X68000CrtcTraceFact]
    public void WriteStandardTimingTrace()
    {
        string path = Environment.GetEnvironmentVariable("WPFAPP_X68000_CRTC_TRACE")!;
        // Standard reset timing, with raster interrupt set to line 200. CPU clock: 10 MHz.
        ushort[] registers = new ushort[24];
        registers[0] = 137; registers[1] = 14; registers[2] = 28; registers[3] = 124;
        registers[4] = 567; registers[5] = 5; registers[6] = 40; registers[7] = 552;
        registers[8] = 27; registers[9] = 200;
        Mfp68901 mfp = new(10_000_000, 4_000_000, serialClockFromTimerB: true);
        X68000Crtc crtc = new(registers, new byte[X68000Profile.TvramBytes], mfp, 10_000_000);
        using StreamWriter writer = new(path);
        writer.WriteLine("cycle,gpip4,gpip6,gpip7");
        int previous = -1;
        for (int cycle = 0; cycle <= 2_800_000; cycle++)
        {
            int pins = mfp.GpipInput & 0xD0;
            if (pins != previous || cycle == 2_800_000)
            {
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{cycle},{(pins >> 4) & 1},{(pins >> 6) & 1},{(pins >> 7) & 1}"));
                previous = pins;
            }
            if (cycle < 2_800_000) crtc.Advance(1);
        }
    }
}
