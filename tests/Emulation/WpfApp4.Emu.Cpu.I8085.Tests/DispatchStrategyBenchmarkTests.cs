using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Framework;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>
/// Pomiar reguły projektu "zmiana przypisania opkodu to wpis w tabeli, zmiana zachowania we wspólnej ścieżce to metoda wirtualna, rozstrzyga pomiar".
/// Jedno zachowanie (dodatkowe 9 stanów T zajętego CALL warunkowego 8085, tablica cykli 8085) w dwóch wykonaniach na tym samym programie i magistrali:
/// A = wpis tabeli z osobnym handlerem (<see cref="TableCallCpu"/>), B = wspólny handler tabeli wołający metodę wirtualną nadpisaną w podklasie (<see cref="VirtualCallCpu"/>).
/// Program: 16 x CNC (zajęty skok) do RET i JMP na początek, czyli ok. połowa kroków to CALL. Release, najlepszy z pięciu, kolejność A/B zmienia się co próbkę.
/// </summary>
// perf-reviewed 2026-12-11: CNC zajęty, 1 mln kroków, Release, najlepszy z 5, 6 uruchomień: A (wpis tabeli) 7,1-7,3 ms (5 uruchomień) i 13,2 ms (jedno, przy obciążonej maszynie);
// B (wspólny handler + metoda wirtualna) 7,1-8,1 ms i 12,4 ms w tym samym obciążonym uruchomieniu; B/A 0,94-1,13 (typowo 1,00-1,01; w uruchomieniu razem z Intel8080PerformanceTests 8,6 / 8,9 ms, 1,04); 0 B w obu. Metoda wirtualna z jednym nadpisaniem
// kosztuje w tej pętli tyle co wpis tabeli (JIT z dynamicznym PGO zwykle odwirtualnia wywołanie jednotypowe); koszt wywołania naprawdę polimorficznego nie jest tu zmierzony.
// Uwaga metodyczna: bieg trzeciego typu (Intel8085Cpu) przez wspólny Step przed pomiarem dawał B ok. 2,5 x wolniejsze, więc kolejność w teście jest istotna.
[Trait("Category", "Performance")]
public sealed class DispatchStrategyBenchmarkTests(ITestOutputHelper output)
{
    private const int Count = 1_000_000;
    private const int Samples = 5;
    private const int Warmups = 20;
    private const int CallsPerLoop = 16;

    // 16 x CNC 0100h (zajęty, bo flaga C po resecie jest zerowa), potem JMP 0000h; pod 0100h RET.
    private static byte[] Program()
    {
        var memory = new byte[65536];
        for (var i = 0; i < CallsPerLoop; i++)
        {
            memory[i * 3] = 0xD4;
            memory[i * 3 + 1] = 0x00;
            memory[i * 3 + 2] = 0x01;
        }

        memory[CallsPerLoop * 3] = 0xC3; // JMP 0000h
        memory[0x0100] = 0xC9; // RET
        return memory;
    }

    [Fact]
    public void Table_Override_Vs_Virtual_Override_Cost_Is_Measured_And_Zero_Alloc()
    {
        var busA = new FlatBus();
        var busB = new FlatBus();
        var busRef = new FlatBus();
        Program().CopyTo(busA.Memory, 0);
        Program().CopyTo(busB.Memory, 0);
        Program().CopyTo(busRef.Memory, 0);
        var table = new TableCallCpu(busA, new NullPorts());
        var virt = new VirtualCallCpu(busB, new NullPorts());

        const int loopSteps = CallsPerLoop * 2 + 1;
        const long loopCycles = CallsPerLoop * (18 + 10) + 10;
        const long expectedCycles = Count / loopSteps * loopCycles + 18; // 1 mln kroków kończy się po pierwszym CNC kolejnej pętli

        // Rozgrzewka w dwóch seriach po 20 par z przerwą: tiered JIT (tier-0 z instrumentacją PGO, potem tier-1 w tle) potrzebuje czasu; przy 10 parach część próbek mierzyła jeszcze kod tier-0 (ok. 25 ms zamiast ok. 10 ms).
        var warmupFailures = 0;
        var warmupWatch = new Stopwatch();
        for (var round = 0; round < 2; round++)
        {
            for (var warmup = 0; warmup < Warmups; warmup++)
            {
                TimeTable(table, warmupWatch, out _);
                TimeVirtual(virt, warmupWatch, out _);
                if (table.TotalCycles != virt.TotalCycles) warmupFailures++;
            }

            Thread.Sleep(300);
        }

        Assert.Equal(0, warmupFailures);
        var (allocatedTable, allocatedVirtual, line) = SampleBoth(table, virt, expectedCycles);
        output.WriteLine($"CNC taken, {Count:N0} steps: {line}");

        // Ważność porównania: oba warianty i produkcyjny Intel8085Cpu dają ten sam stan, pamięć i sumę cykli. Produkcyjny rdzeń liczony PO pomiarze: jego wcześniejszy bieg przez wspólny Step zmieniał czasy (B ok. 2,5 x wolniejsze) przez profil JIT.
        var production = new Intel8085Cpu(busRef, new NullPorts());
        for (var i = 0; i < Count; i++) production.Step();
        Assert.Equal(expectedCycles, production.TotalCycles);
        AssertSameState(production, table, busRef, busA);
        AssertSameState(production, virt, busRef, busB);
        Assert.Equal(0, allocatedTable);
        Assert.Equal(0, allocatedVirtual);
    }

    private static (long AllocatedTable, long AllocatedVirtual, string Line) SampleBoth(TableCallCpu table, VirtualCallCpu virt, long expectedCycles)
    {
        double bestTable = double.MaxValue, bestVirtual = double.MaxValue;
        long allocatedTable = 0, allocatedVirtual = 0;
        var tableTimes = new double[Samples];
        var virtualTimes = new double[Samples];
        var stopwatch = new Stopwatch();
        for (var sample = 0; sample < Samples; sample++)
        {
            // Parzyste: A pierwsze, nieparzyste: B pierwsze, żeby nagrzanie i szum nie faworyzowały jednego wariantu.
            if ((sample & 1) == 0)
            {
                allocatedTable = Math.Max(allocatedTable, TimeTable(table, stopwatch, out tableTimes[sample]));
                allocatedVirtual = Math.Max(allocatedVirtual, TimeVirtual(virt, stopwatch, out virtualTimes[sample]));
            }
            else
            {
                allocatedVirtual = Math.Max(allocatedVirtual, TimeVirtual(virt, stopwatch, out virtualTimes[sample]));
                allocatedTable = Math.Max(allocatedTable, TimeTable(table, stopwatch, out tableTimes[sample]));
            }

            bestTable = Math.Min(bestTable, tableTimes[sample]);
            bestVirtual = Math.Min(bestVirtual, virtualTimes[sample]);
            Assert.Equal(expectedCycles, table.TotalCycles);
            Assert.Equal(expectedCycles, virt.TotalCycles);
        }

        var line = $"A table entry best {bestTable:F1} ms [{Format(tableTimes)}], {allocatedTable} B; " +
                   $"B virtual method best {bestVirtual:F1} ms [{Format(virtualTimes)}], {allocatedVirtual} B; B/A {bestVirtual / bestTable:F2}";
        return (allocatedTable, allocatedVirtual, line);
    }

    private static void AssertSameState(Intel8085Cpu expected, Intel8080Cpu actual, FlatBus expectedBus, FlatBus actualBus)
    {
        Assert.Equal(expected.Registers.ToArray(), actual.Registers.ToArray());
        Assert.Equal(expected.TotalCycles, actual.TotalCycles);
        Assert.True(expectedBus.Memory.AsSpan().SequenceEqual(actualBus.Memory), "pamięć (stos) różni się");
    }

    private static string Format(double[] times) => string.Join(", ", times.Select(time => time.ToString("F1", CultureInfo.InvariantCulture)));

    private static long TimeTable(TableCallCpu cpu, Stopwatch stopwatch, out double milliseconds)
    {
        cpu.Reset();
        var before = GC.GetAllocatedBytesForCurrentThread();
        stopwatch.Restart();
        RunTable(cpu);
        stopwatch.Stop();
        milliseconds = stopwatch.Elapsed.TotalMilliseconds;
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static long TimeVirtual(VirtualCallCpu cpu, Stopwatch stopwatch, out double milliseconds)
    {
        cpu.Reset();
        var before = GC.GetAllocatedBytesForCurrentThread();
        stopwatch.Restart();
        RunVirtual(cpu);
        stopwatch.Stop();
        milliseconds = stopwatch.Elapsed.TotalMilliseconds;
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // Osobne pętle na typach konkretnych, jak w Intel8080PerformanceTests.
    private static void RunTable(TableCallCpu cpu)
    {
        for (var i = 0; i < Count; i++) cpu.Step();
    }

    private static void RunVirtual(VirtualCallCpu cpu)
    {
        for (var i = 0; i < Count; i++) cpu.Step();
    }

    /// <summary>Wariant A: CALL warunkowy 8085 jako osobny handler we wpisie tabeli (stała 9 dodatkowych stanów przy skoku).</summary>
    private sealed class TableCallCpu(IBus bus, IPortBus ports) : Intel8080Cpu(Intel8085Config.Default, bus, ports)
    {
        protected override unsafe void Configure(OpcodeTable<Intel8080Cpu> table)
        {
            base.Configure(table);
            for (var cc = 0; cc < 8; cc++) table.Set((byte)(0xC4 | (cc << 3)), &Ccc, Config.OpcodeCycles[0xC4 | (cc << 3)]);
        }

        private static int Ccc(Intel8080Cpu c)
        {
            var s = Unsafe.As<TableCallCpu>(c); // setter ProgramCounter jest protected: dostęp tylko przez typ pochodny
            var address = s.FetchWord();
            if (!s.Condition((s.Op >> 3) & 7)) return 0;
            s.Push((ushort)s.ProgramCounter);
            s.ProgramCounter = address;
            return 9;
        }
    }

    /// <summary>Wariant B: wspólny handler tabeli (ta sama ścieżka co A) pyta wirtualną metodę o dodatkowe stany; baza zwraca 6 jak 8080.</summary>
    private abstract class VirtualCallBase(IBus bus, IPortBus ports) : Intel8080Cpu(Intel8085Config.Default, bus, ports)
    {
        protected virtual int TakenCallExtraCycles() => 6;

        protected override unsafe void Configure(OpcodeTable<Intel8080Cpu> table)
        {
            base.Configure(table);
            for (var cc = 0; cc < 8; cc++) table.Set((byte)(0xC4 | (cc << 3)), &Ccc, Config.OpcodeCycles[0xC4 | (cc << 3)]);
        }

        private static int Ccc(Intel8080Cpu c)
        {
            var s = Unsafe.As<VirtualCallBase>(c);
            var address = s.FetchWord();
            if (!s.Condition((s.Op >> 3) & 7)) return 0;
            s.Push((ushort)s.ProgramCounter);
            s.ProgramCounter = address;
            return s.TakenCallExtraCycles();
        }
    }

    private sealed class VirtualCallCpu(IBus bus, IPortBus ports) : VirtualCallBase(bus, ports)
    {
        protected override int TakenCallExtraCycles() => 9;
    }

}
