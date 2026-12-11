using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8080;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>
/// Programy referencyjne CP/M poza repozytorium: katalog z <c>CPUREF_DIR</c> (domyślnie <c>E:\emulators\cpu-vibe-008\data</c>).
/// Testy są pomijane (Skip), gdy plików brak; pliki nigdy nie trafiają do repozytorium.
/// </summary>
public sealed class Intel8080ReferenceProgramTests(ITestOutputHelper output)
{
    private static readonly string[] RegisterNames = ["A", "B", "C", "D", "E", "H", "L", "SP", "PC", "F"];

    private const string DefaultDirectory = @"E:\emulators\cpu-vibe-008\data";
    private const long ZexdocStepLimit = 20_000_000;

    [CpuRefFact]
    public void CpuDiag_Prints_Operational_Message()
    {
        var program = ReadReferenceFile("cpudiag.bin");

        var bus = new FlatBus();
        var run = RunCpm(new Intel8080Cpu(bus, new NullPorts()), bus, program, 5_000_000);

        Assert.Contains("CPU IS OPERATIONAL", run.Output);
        Assert.DoesNotContain("FAILED", run.Output);
    }

    [CpuRefFact]
    public void ZexDoc_Output_Matches_Reference_Cpu8080()
    {
        // zexdoc.com to ćwiczenie dla Z80; na 8080 aliasy i nieznane opkody dają deterministyczny przebieg,
        // więc porównujemy go z wzorcowym Cpu8080 (wyjście BDOS, kroki, cykle, rejestry, pamięć) w limicie kroków.
        var program = ReadReferenceFile("zexdoc.com");

        var busA = new FlatBus();
        var busB = new FlatBus();
        var actual = RunCpm(new Intel8080Cpu(busA, new NullPorts()), busA, program, ZexdocStepLimit);
        var expected = RunCpm(new Cpu8080(busB, new NullPorts()), busB, program, ZexdocStepLimit);

        // Przebieg nie może być pusty, bo porównanie dwóch pustych wyników niczego nie dowodzi.
        Assert.True(actual.Steps > 1000, $"zexdoc zakończył się po {actual.Steps} krokach");
        Assert.NotEmpty(actual.Output);
        Assert.Equal(expected.Output, actual.Output);
        Assert.Equal(expected.Steps, actual.Steps);
        Assert.Equal(expected.Cycles, actual.Cycles);
        Assert.Equal(expected.Registers, actual.Registers);
        Assert.True(busB.Memory.AsSpan().SequenceEqual(busA.Memory), "pamięć po przebiegu różna");
    }

    private static string ReferencePath(string name)
    {
        var directory = Environment.GetEnvironmentVariable("CPUREF_DIR");
        return Path.Combine(string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory, name);
    }

    private static byte[] ReadReferenceFile(string name) => File.ReadAllBytes(ReferencePath(name));

    /// <summary>Pomija test, gdy brakuje cpudiag.bin lub zexdoc.com (katalog jak w <see cref="ReferencePath"/>).</summary>
    private sealed class CpuRefFactAttribute : FactAttribute
    {
        public CpuRefFactAttribute()
        {
            if (!File.Exists(ReferencePath("cpudiag.bin")) || !File.Exists(ReferencePath("zexdoc.com")))
                Skip = "Brak programów referencyjnych: ustaw CPUREF_DIR (poza repo).";
        }
    }

    /// <summary>Uruchamia program CP/M od $0100 z minimalnym BDOS (CALL 5: funkcje 2 i 9); koniec: skok do $0000, HLT albo limit kroków.</summary>
    private CpmRun RunCpm(IDebuggableCpu cpu, FlatBus bus, byte[] program, long maxSteps)
    {
        program.CopyTo(bus.Memory, 0x100);
        bus.Memory[0] = 0xC3; // warm boot
        bus.Memory[5] = 0xC9; // BDOS wejście: RET, funkcję obsługuje test przed krokiem
        bus.Memory[6] = 0x00;
        bus.Memory[7] = 0xFF; // góra TPA
        cpu.SetRegister("PC", 0x100);
        cpu.SetRegister("SP", 0xFF00);

        var text = new StringBuilder();
        long steps = 0;
        while (steps < maxSteps)
        {
            var pc = cpu.ProgramCounter;
            if (pc == 0 && steps > 0) break;
            if (pc == 5) Bdos(cpu, bus, text);
            var result = cpu.Step();
            steps++;
            if (result.Halted) break;
        }

        var registers = string.Join(' ', RegisterNames.Select(name => $"{name}={cpu.GetRegister(name):X}"));
        var run = new CpmRun(text.ToString(), steps, cpu.TotalCycles, registers);
        output.WriteLine($"{cpu.Name}: {steps:N0} steps, {run.Cycles:N0} cycles, {registers}, output [{run.Output.Replace('\n', '|').Replace('\r', ' ')}]");
        return run;
    }

    private static void Bdos(IDebuggableCpu cpu, FlatBus bus, StringBuilder text)
    {
        switch (cpu.GetRegister("C"))
        {
            case 2:
                text.Append((char)cpu.GetRegister("E"));
                break;
            case 9:
                for (var address = (ushort)((cpu.GetRegister("D") << 8) | cpu.GetRegister("E")); bus.Memory[address] != (byte)'$' && text.Length < 100_000; address++)
                    text.Append((char)bus.Memory[address]);
                break;
        }
    }

    private sealed record CpmRun(string Output, long Steps, long Cycles, string Registers);
}

/// <summary>Płaska pamięć 64 KiB.</summary>
internal sealed class FlatBus : IBus
{
    public byte[] Memory { get; } = new byte[65536];

    public byte Read(uint address) => Memory[address & 0xFFFF];

    public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
}

internal sealed class NullPorts : IPortBus
{
    public byte In(ushort port) => 0xFF;

    public void Out(ushort port, byte value) { }
}
