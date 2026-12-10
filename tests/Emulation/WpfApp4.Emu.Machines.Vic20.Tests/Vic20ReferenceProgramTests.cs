using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>
/// Runs the VIA programs of the VICE testprogs (<c>VIC20/viavarious</c>) on the VIC-20 with the real KERNAL and 8 KB at $2000.
/// Needs <c>VICE_TESTPROGS_DIR</c> (the repository's root) and the VIC-20 ROMs in <c>roms/vic20</c>; without them every case returns at once.
/// Each program sets the border ($900F) to 5 (green) when all its sub tests agree with the reference dumps taken from a real VIC-20, or to 2 (red).
/// </summary>
public sealed class Vic20ReferenceProgramTests(ITestOutputHelper output)
{
    private static readonly long CycleLimit = long.Parse(Environment.GetEnvironmentVariable("VIA_REF_CYCLES") ?? "40000000", CultureInfo.InvariantCulture);

    public static IEnumerable<object[]> Programs() =>
        new[] { "via1", "via2", "via3", "via3a", "via4", "via4a", "via5", "via5a", "via9", "via10", "via11", "via12", "via13", "via20", "via21" }
            .Select(name => new object[] { $"viavarious/{name}.prg" });

    [Theory]
    [MemberData(nameof(Programs))]
    public void ProgramPasses(string relative)
    {
        string? root = Environment.GetEnvironmentVariable("VICE_TESTPROGS_DIR");
        string? roms = Vic20MachineTests.RomDirectory();
        string path = root is null ? "" : Path.Combine(root, "VIC20", relative);
        if (roms is null || !File.Exists(path))
            return;

        var set = new Vic20RomSet(File.ReadAllBytes(Path.Combine(roms, "vic20-basic.901486-01.bin")), File.ReadAllBytes(Path.Combine(roms, "vic20-kernal.901486-07.bin")),
            File.ReadAllBytes(Path.Combine(roms, "vic20-characters.901460-03.bin")));
        var machine = Vic20Machine.Create(set, Vic6560Standard.Pal, ramBlocks: Vic20RamBlocks.At2000).Machine;
        machine.Run(3_000_000, CancellationToken.None); // KERNAL boot to the BASIC prompt

        byte[] prg = File.ReadAllBytes(path);
        int load = prg[0] | (prg[1] << 8);
        for (int i = 2; i < prg.Length; i++)
            machine.Bus.Write((uint)(load + i - 2), prg[i]);

        // The program starts with a BASIC line "SYS <start>": the digits follow the $9E token.
        int tokenAt = Array.IndexOf(prg, (byte)0x9E, 2);
        int start = 0;
        for (int i = tokenAt + 1; i < prg.Length && prg[i] is >= (byte)'0' and <= (byte)'9'; i++)
            start = start * 10 + (prg[i] - '0');

        var cpu = (IDebuggableCpu)machine.Cpu;
        machine.Cpu.Step();
        cpu.SetRegister("PC", start);

        long cycles = 0;
        int border = 0;
        int stable = 0;
        while (cycles < CycleLimit && stable < 3)
        {
            machine.Run(200_000, CancellationToken.None);
            cycles += 200_000;
            border = machine.Bus.Read(0x900F) & 0x07;
            stable = border is 2 or 5 ? stable + 1 : 0;
        }

        output.WriteLine($"{relative}: border={border} after {cycles} cycles, PC={cpu.GetRegister("PC"):X4} start={start}");
        // The programs keep one result byte per sub test at $1F00 (5 = agrees with the reference, 2 = differs, 6 = not run), the measured
        // 256 bytes at $2000 + n*$100 and the reference at $3000 + n*$100.
        for (int n = 0; n < 16; n++)
        {
            int result = machine.Bus.Read((uint)(0x1F00 + n));
            if (result is not (2 or 5)) continue;
            var differences = Enumerable.Range(0, 256).Where(i => machine.Bus.Read((uint)(0x2000 + (n * 256) + i)) != machine.Bus.Read((uint)(0x3000 + (n * 256) + i))).Take(6)
                .Select(i => $"+{i:X2}: {machine.Bus.Read((uint)(0x2000 + (n * 256) + i)):X2} (ref {machine.Bus.Read((uint)(0x3000 + (n * 256) + i)):X2})");
            output.WriteLine($"  sub test {n}: {(result == 5 ? "ok" : "DIFFERS")} {string.Join(", ", differences)}");
        }
        Assert.True(border == 5, $"{relative}: border {border} after {cycles} cycles (5 = every sub test agrees with the reference)");
    }
}
