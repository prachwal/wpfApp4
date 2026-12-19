using WpfApp4.Emu.Machines.Msx;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class CmdTimingsRomFactAttribute : FactAttribute
{
    public CmdTimingsRomFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WPFAPP_MSX_CMD_TIMINGS_DIR")))
            Skip = "Set WPFAPP_MSX_CMD_TIMINGS_DIR to the test ROM and C-BIOS directory.";
    }
}

public sealed class CmdTimingsRomTests(ITestOutputHelper output)
{
    [CmdTimingsRomFact]
    public void PublicRomRunsScreenFiveCommandAndCpuProbe()
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_MSX_CMD_TIMINGS_DIR")!;
        var cartridge = MsxCartridgeImage.Create(File.ReadAllBytes(Path.Combine(directory, "msx-cmd-cpu.rom")), "cmd_cpu",
            MsxCartridgeType.Linear); // The published ROM fits in its first 16 KiB bank.
        byte[] bios = [.. File.ReadAllBytes(Path.Combine(directory, "cbios_main_msx2.rom")),
            .. File.ReadAllBytes(Path.Combine(directory, "cbios_logo_msx2.rom"))];
        var built = MsxMachine.Create(bios,
            cartridge: cartridge, msx2SubRom: File.ReadAllBytes(Path.Combine(directory, "cbios_sub.rom")));
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        var vdp = bus.Vdp2!;
        List<(long Cycle, byte Border, bool Busy)> edges = [];
        int previous = -1;
        long end = 0;
        long limit = 100_000_000;
        bool entered = false;
        long configureAt = 0;
        int configuration = 0;
        int cpuWrites = 0;
        while (built.Machine.TotalCpuCycles < limit && (end == 0 || built.Machine.TotalCpuCycles < end))
        {
            if (configuration == 3 && vdp.Mode == 12 && vdp.Registers[7] == 8)
            {
                ushort pc = (ushort)built.Machine.Cpu.ProgramCounter;
                if (bus.Read(pc) == 0xED && bus.Read((ushort)(pc + 1)) == 0xA3) cpuWrites++;
            }
            built.Machine.RunInstruction();
            if (built.Machine.Cpu.ProgramCounter == 0x4010) entered = true;
            if (!entered || vdp.Mode != 12) continue;
            long cycles = built.Machine.TotalCpuCycles;
            if (configuration == 0 && vdp.Registers[7] == 0x0F)
            {
                bus.Keyboard.SetKey(6, 6, true); // F2: portrait
                configureAt = cycles;
                configuration = 1;
            }
            else if (configuration == 1 && cycles >= configureAt + 60_000)
            {
                bus.Keyboard.SetKey(6, 6, false);
                bus.Keyboard.SetKey(8, 7, true); // Right: LMMM
                configuration = 2;
            }
            else if (configuration == 2 && cycles >= configureAt + 120_000)
            {
                bus.Keyboard.SetKey(8, 7, false);
                configuration = 3;
                edges.Clear();
                previous = -1;
                end = cycles + 180_000;
            }
            if (configuration != 3) continue;
            byte border = vdp.Registers[7];
            if (border == previous) continue;
            previous = border;
            edges.Add((built.Machine.TotalCpuCycles, border, (vdp.CaptureState().Status[2] & 1) != 0));
        }
        foreach (var edge in edges) output.WriteLine($"{edge.Cycle}: border={edge.Border:X2}, busy={edge.Busy}");
        List<long> tails = [];
        for (int i = 1; i + 1 < edges.Count; i++)
            if (edges[i - 1].Border == 8 && edges[i].Border == 15 && edges[i].Busy
                && edges[i + 1].Border == 1 && !edges[i + 1].Busy)
                tails.Add(edges[i + 1].Cycle - edges[i].Cycle);

        Assert.True(tails.Count >= 2, $"Missing CPU-to-command tail: {string.Join(',', edges)}");
        Assert.True(cpuWrites >= 2048, $"Only {cpuWrites} OUTI instructions during CPU push.");
        // The published FS-A1 photograph shows about five 8-line grid rows of white
        // after the CPU push. Perspective and frame variation make this a coarse bound.
        Assert.All(tails, tail => Assert.InRange(tail, 32 * 228L, 48 * 228L));
    }
}
