using System.Globalization;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>Test that needs nestest.nes and nestest.log from NESREF_DIR (outside the repo); skipped when they are missing.</summary>
public sealed class NesrefFactAttribute : FactAttribute
{
    public NesrefFactAttribute(params string[] files)
    {
        foreach (var file in files)
        {
            if (!File.Exists(NesRef.Resolve(file)))
            {
                Skip = $"Missing {file} in {NesRef.Directory}: set NESREF_DIR to the folder with the NES test files (outside the repo).";
                return;
            }
        }
    }
}

internal static class NesRef
{
    public static string Directory { get; } =
        Environment.GetEnvironmentVariable("NESREF_DIR") is { Length: > 0 } dir
            ? dir
            : @"C:\Users\przem\source\_nesref";

    public static string Resolve(string relativePath)
    {
        string path = Path.Combine(Directory, relativePath);
        if (File.Exists(path))
        {
            return path;
        }

        const string suitePrefix = "nes-test-roms/";
        if (relativePath.StartsWith(suitePrefix, StringComparison.OrdinalIgnoreCase))
        {
            string localSuitePath = Path.Combine(Directory, relativePath[suitePrefix.Length..]);
            if (File.Exists(localSuitePath))
            {
                return localSuitePath;
            }
        }

        if (relativePath is "nestest.nes" or "nestest.log")
        {
            string localNestestPath = Path.Combine(Directory, "other", relativePath);
            if (File.Exists(localNestestPath))
            {
                return localNestestPath;
            }
        }

        return path;
    }
}

public sealed class NestestTests
{
    // Format of nestest.log (nintendulator): "C000  4C F5 C5  JMP ...  A:00 X:00 Y:00 P:24 SP:FD PPU:  0, 21 CYC:7".
    [NesrefFact("nestest.nes", "nestest.log")]
    public void Nestest_Automation_Matches_Log()
    {
        var machine = NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve("nestest.nes")));
        var cpu = machine.Cpu;
        var lines = File.ReadAllLines(NesRef.Resolve("nestest.log"));
        // Automation mode: start at $C000 with the reset state of a real run (CYC:7 after the reset sequence).
        cpu.SetRegister("PC", 0xC000);
        cpu.SetRegister("SP", 0xFD);
        cpu.SetRegister("P", 0x24);
        long startCycles = cpu.TotalCycles;

        int checkedLines = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                continue;
            }

            string expected = line[..Math.Min(line.Length, 4)] + " " + line[line.IndexOf("A:", StringComparison.Ordinal)..line.IndexOf(" PPU:", StringComparison.Ordinal)];
            string actual = $"{cpu.ProgramCounter:X4} A:{cpu.GetRegister("A"):X2} X:{cpu.GetRegister("X"):X2} Y:{cpu.GetRegister("Y"):X2} P:{cpu.GetRegister("P"):X2} SP:{cpu.GetRegister("SP"):X2}";
            Assert.True(expected == actual, $"Line {checkedLines + 1}: expected '{expected}', got '{actual}'");

            long cyc = int.Parse(line.AsSpan(line.IndexOf("CYC:", StringComparison.Ordinal) + 4), CultureInfo.InvariantCulture);
            Assert.True(cyc == cpu.TotalCycles - startCycles + 7, $"Line {checkedLines + 1}: expected CYC:{cyc}, got {cpu.TotalCycles - startCycles + 7}");

            cpu.Step();
            checkedLines++;
        }

        Assert.Equal(8991, checkedLines);
        Assert.Equal(0, machine.Bus.Ram[0x0002]);
        Assert.Equal(0, machine.Bus.Ram[0x0003]);
    }
}
