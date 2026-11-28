using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Cpm.Tests;

/// <summary>
/// CPU self-test programs run on the CP/M machine. The binaries are not part of the repository: put them in the
/// ignored <c>roms/cpm</c> folder. A test with <c>optInVariable</c> also needs that variable set to 1.
/// </summary>
public sealed class ExerciserFactAttribute : FactAttribute
{
    public ExerciserFactAttribute(string file, string? optInVariable = null)
    {
        if (optInVariable is not null && Environment.GetEnvironmentVariable(optInVariable) != "1")
        {
            Skip = $"Takes minutes: set {optInVariable}=1 to run it.";
        }
        else if (ExerciserTests.Find(file) is null)
        {
            Skip = $"Local test program required: roms/cpm/{file}";
        }
    }
}

public sealed class ExerciserTests(ITestOutputHelper output)
{
    [ExerciserFact("DIAG8080.COM")]
    public void Diag8080_ShouldPassOnThe8080() => RunExerciser("cpm-8080", "DIAG8080.COM", 2_000_000_000, "WSZYSTKIE TESTY ZALICZONE");

    [ExerciserFact("zexdoc.com", "WPFAPP4_ZEXDOC")]
    public void Zexdoc_ShouldPassOnTheZ80() => RunExerciser("cpm-z80", "zexdoc.com", 100_000_000_000, "Tests complete");

    internal static string? Find(string file)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "cpm", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private void RunExerciser(string profileId, string file, long maximumCycles, string success)
    {
        using CpmHost host = new(profileId);
        host.Cpm.StartProgram(File.ReadAllBytes(Find(file)!));
        host.Output.Clear();

        long executed = 0;
        while (!host.Cpm.IsAtPrompt && executed < maximumCycles)
        {
            executed += host.Cpm.Machine.Run(1_000_000, CancellationToken.None).CyclesExecuted;
        }

        string printed = host.Output.ToString();
        output.WriteLine(printed);
        output.WriteLine($"{executed} cycles");
        Assert.True(host.Cpm.IsAtPrompt, "The program did not finish.\n" + printed);
        Assert.Contains(success, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("ERROR", printed, StringComparison.Ordinal);
    }
}
