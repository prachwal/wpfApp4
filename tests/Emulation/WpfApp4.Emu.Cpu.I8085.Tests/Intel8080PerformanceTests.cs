using System.Diagnostics;
using System.Globalization;
using WpfApp4.Emu.Cpu.I8080;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>
/// Bramka wydajności pilota: 1 mln kroków na <see cref="Intel8080Cpu"/> nie dłużej niż 1,5 x na <see cref="Cpu8080"/>
/// (to samo urządzenie, Release, najlepszy z pięciu przebiegów), 0 B alokacji. Oba rdzenie mierzone w jednym teście, kolejność zmienia się co próbkę.
/// </summary>
[Trait("Category", "Performance")]
public sealed class Intel8080PerformanceTests(ITestOutputHelper output)
{
    private const double MaxRatio = 1.5;
    private const int Samples = 5;
    private const int Warmups = 10;

    private static readonly byte[] MixedProgram =
    [
        0x21, 0x00, 0x80,       // LXI H,8000h
        0x36, 0x01,             // MVI M,01h
        0x06, 0xFF,             // loop: MVI B,FFh
        0x7E,                   // body: MOV A,M
        0x86,                   // ADD M
        0x34,                   // INR M
        0x05,                   // DCR B
        0xC2, 0x07, 0x00,       // JNZ body
        0xC3, 0x05, 0x00,       // JMP loop
    ];

    [Fact]
    public void Jmp_Loop_Time_Within_1_5x_Of_Cpu8080_And_Zero_Alloc()
    {
        const int count = 1_000_000;
        var program = new byte[] { 0xC3, 0x00, 0x00 }; // JMP 0000h
        Measure("JMP loop", program, count, expectedCycles: count * 10L, expectedPc: 0);
    }

    [Fact]
    public void Mixed_Program_Time_Within_1_5x_Of_Cpu8080_And_Zero_Alloc()
    {
        const int loops = 1_000;
        const int count = 2 + loops * 1_277; // ok. 1,28 mln kroków
        Measure("mixed program", MixedProgram, count, expectedCycles: 20 + loops * 9_962L, expectedPc: 0x0005);
    }

    private void Measure(string label, byte[] program, int count, long expectedCycles, ushort expectedPc)
    {
        var busA = LoadProgram(program);
        var busB = LoadProgram(program);
        var intel = new Intel8080Cpu(busA, new NullPorts());
        var reference = new Cpu8080(busB, new NullPorts());

        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            intel.Reset();
            RunIntel(intel, count);
            reference.Reset();
            Run8080(reference, count);
        }

        double bestIntel = double.MaxValue, bestReference = double.MaxValue;
        long allocatedIntel = 0;
        var stopwatch = new Stopwatch();
        var intelTimes = new double[Samples];
        var referenceTimes = new double[Samples];
        for (var sample = 0; sample < Samples; sample++)
        {
            // Kolejność zmienia się co próbkę (parzyste: Cpu8080 pierwszy, nieparzyste: Intel pierwszy), żeby nagrzanie i szum nie faworyzowały jednego rdzenia.
            if ((sample & 1) == 0)
            {
                referenceTimes[sample] = TimeReference(reference, count, stopwatch);
                (intelTimes[sample], var allocated) = TimeIntel(intel, count, stopwatch);
                allocatedIntel = Math.Max(allocatedIntel, allocated);
            }
            else
            {
                (intelTimes[sample], var allocated) = TimeIntel(intel, count, stopwatch);
                allocatedIntel = Math.Max(allocatedIntel, allocated);
                referenceTimes[sample] = TimeReference(reference, count, stopwatch);
            }

            bestReference = Math.Min(bestReference, referenceTimes[sample]);
            bestIntel = Math.Min(bestIntel, intelTimes[sample]);

            Assert.Equal(expectedPc, (ushort)intel.ProgramCounter);
            Assert.Equal(expectedCycles, intel.TotalCycles);
            Assert.Equal(reference.TotalCycles, intel.TotalCycles);
        }

        var ratio = bestIntel / bestReference;
        output.WriteLine($"{label}, {count:N0} steps: Cpu8080 best {bestReference:F1} ms [{Format(referenceTimes)}], Intel8080Cpu best {bestIntel:F1} ms [{Format(intelTimes)}], ratio {ratio:F2}, allocations {allocatedIntel} B");
        Assert.Equal(0, allocatedIntel);
        Assert.True(ratio <= MaxRatio, $"{label}: Intel8080Cpu {bestIntel:F1} ms vs Cpu8080 {bestReference:F1} ms = {ratio:F2}x (limit {MaxRatio}x)");
    }

    private static double TimeReference(Cpu8080 cpu, int count, Stopwatch stopwatch)
    {
        cpu.Reset();
        stopwatch.Restart();
        Run8080(cpu, count);
        stopwatch.Stop();
        return stopwatch.Elapsed.TotalMilliseconds;
    }

    private static (double Milliseconds, long Allocated) TimeIntel(Intel8080Cpu cpu, int count, Stopwatch stopwatch)
    {
        cpu.Reset();
        var before = GC.GetAllocatedBytesForCurrentThread();
        stopwatch.Restart();
        RunIntel(cpu, count);
        stopwatch.Stop();
        return (stopwatch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static string Format(double[] times) => string.Join(", ", times.Select(time => time.ToString("F1", CultureInfo.InvariantCulture)));

    private static FlatBus LoadProgram(byte[] program)
    {
        var bus = new FlatBus();
        program.CopyTo(bus.Memory, 0);
        return bus;
    }

    // Osobne pętle na typach konkretnych: bez wywołań interfejsowych, jak w Cpu8080PerformanceTests.
    private static void RunIntel(Intel8080Cpu cpu, int count)
    {
        for (var i = 0; i < count; i++) cpu.Step();
    }

    private static void Run8080(Cpu8080 cpu, int count)
    {
        for (var i = 0; i < count; i++) cpu.Step();
    }
}
