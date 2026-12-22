using System.Globalization;
using System.Diagnostics;
using System.Reflection;
using WpfApp4.Emu.Music.AdLib;

// Diagnostic access to native-rate samples avoids the host resampler in the comparison.
var chip = new AdLibOpl2(3_579_545);
var generate = typeof(AdLibOpl2).GetMethod("GenerateChipSample", BindingFlags.Instance | BindingFlags.NonPublic)!
    .CreateDelegate<Func<double>>(chip);
if (args.Contains("--benchmark"))
{
    foreach (var channel in Enumerable.Range(0, 9))
    {
        int[] offsets = [0, 1, 2, 8, 9, 10, 16, 17, 18];
        foreach (var (register, value) in new (int, int)[] {
            (0x20 + offsets[channel], 0x21), (0x23 + offsets[channel], 0x21),
            (0x60 + offsets[channel], 0xf2), (0x63 + offsets[channel], 0xf2),
            (0x80 + offsets[channel], 0x45), (0x83 + offsets[channel], 0x45),
            (0xa0 + channel, 0x44), (0xb0 + channel, 0x32) })
        {
            chip.Out(0x388, (byte)register); chip.Out(0x389, (byte)value);
        }
    }
    for (var i = 0; i < 10_000; i++) generate();
    for (var run = 0; run < 5; run++)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        double sum = 0;
        for (var i = 0; i < 100_000; i++) sum += generate();
        var elapsed = Stopwatch.GetElapsedTime(start);
        Console.WriteLine($"{run}: {elapsed.TotalMilliseconds:F1} ms, {GC.GetAllocatedBytesForCurrentThread() - allocated} B, checksum {sum}");
    }
    return;
}
while (Console.ReadLine() is { } line)
{
    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 0) continue;
    int Number(int index) => int.Parse(parts[index], CultureInfo.InvariantCulture);
    switch (parts[0])
    {
        case "w":
            chip.Out(0x388, checked((byte)Number(1)));
            chip.Out(0x389, checked((byte)Number(2)));
            break;
        case "s":
            for (var i = 0; i < Number(1); i++) Console.WriteLine($"s {(int)generate()}");
            break;
        case "t": chip.Advance(Number(1)); break;
        case "r": Console.WriteLine($"r {chip.Status}"); break;
        default: throw new InvalidDataException("Invalid trace command.");
    }
}
