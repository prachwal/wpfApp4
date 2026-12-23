namespace WpfApp4.Emu.Machines.Trs80.Tests;

/// <summary>Skipped unless the user has put the files in the ignored <c>roms/trs80-model-1</c> folder.</summary>
public sealed class LocalTrs80FactAttribute : FactAttribute
{
    public LocalTrs80FactAttribute(params string[] files)
    {
        string[] missing = [.. files.Where(file => LocalTrs80Files.Find(file) is null)];
        if (missing.Length > 0)
        {
            Skip = "Local file required: roms/trs80-model-1/" + string.Join(", ", missing);
        }
    }
}

internal static class LocalTrs80Files
{
    public static string? Find(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "trs80-model-1", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>The original Radio Shack Level II ROMs, revisions 1.3 (default) and 1.2.</summary>
public sealed class Trs80RealRomTests
{
    private const string Rom13 = "trs80-level2.rom";
    private const string Rom12 = "trs80-level2-v1.2.rom";
    private const string DosDisk = "newdos80.jv1";

    [LocalTrs80Fact(Rom13)]
    public void Level2Revision13_ShouldBootAndEvaluate() => BootAndEvaluate(Rom13, "MEM SIZE?", "R/S L2 BASIC");

    [LocalTrs80Fact(Rom13)]
    public void TextQueuedImmediatelyAfterMemorySizeReturnIsAccepted()
    {
        Trs80Machine trs = Create(Rom13);
        Trs80MachineTests.Run(trs, 6_000_000);
        Assert.StartsWith("MEM SIZE?", trs.Video.ReadText(), StringComparison.Ordinal);
        Queue(trs, "\rPRINT 6*7\r");
        Trs80MachineTests.Run(trs, 20_000_000);
        Assert.Contains(" 42", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    [LocalTrs80Fact(Rom12)]
    public void Level2Revision12_ShouldBootAndEvaluate() => BootAndEvaluate(Rom12, "MEMORY SIZE?", "RADIO SHACK LEVEL II BASIC");

    [LocalTrs80Fact(Rom13)]
    public void ProgramPastedAtOnce_ShouldBeAcceptedCompletelyAndRun()
    {
        Trs80Machine trs = BootToReady(Rom13);

        Queue(trs, "10 FOR I=1 TO 5\r20 PRINT I*I;\r30 NEXT I\r40 PRINT\"DONE\"\rRUN\r");
        Trs80MachineTests.Run(trs, 40_000_000);

        Assert.Contains(" 1  4  9  16  25 DONE", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    [LocalTrs80Fact(Rom13)]
    public void Level2Lprint_ShouldSendTextAndCarriageReturnToThePrinter()
    {
        Trs80Printer printer = new();
        WpfApp4.Emu.Devices.Printers.PrintCapture capture = new();
        printer.Attach(capture);
        Trs80ExpansionInterface expansion = new(printer: printer);
        Trs80Machine trs = Trs80Machine.Create(File.ReadAllBytes(LocalTrs80Files.Find(Rom13)!), disk: expansion);
        Trs80MachineTests.Run(trs, 6_000_000);
        Queue(trs, "\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("READY", StringComparison.Ordinal), 40_000_000);
        Trs80MachineTests.Run(trs, 1_000_000);

        Type(trs, "LPRINT \"HI\"\r");

        Assert.Equal([(byte)'H', (byte)'I', (byte)13], capture.ToArray());
    }

    [LocalTrs80Fact(Rom13)]
    public void CsaveAndCload_ShouldRoundTripAProgramThroughAWavTape()
    {
        string tape = Path.Combine(Path.GetTempPath(), $"trs80-csave-{Guid.NewGuid():N}.wav");
        try
        {
            Trs80Machine trs = BootToReady(Rom13);
            Type(trs, "10 PRINT \"TAPE WORKS\"\r");
            trs.Cassette.Deck.Insert(tape, writable: true);
            trs.Cassette.Deck.Record();
            Type(trs, "CSAVE\"A\"\r");
            RunUntil(trs, () => !trs.Cassette.Deck.MotorOn, 100_000_000);
            trs.Cassette.Deck.Stop();
            trs.Cassette.Deck.Eject();
            Assert.True(new FileInfo(tape).Length > 10_000, "CSAVE wrote nothing to the tape.");

            Type(trs, "NEW\rCLS\rLIST\r");
            Trs80MachineTests.Run(trs, 4_000_000);
            Assert.DoesNotContain("TAPE WORKS", trs.Video.ReadText(), StringComparison.Ordinal);

            trs.Cassette.Deck.Insert(tape, writable: false);
            trs.Cassette.Deck.Play();
            Type(trs, "CLOAD\r");
            RunUntil(trs, () => !trs.Cassette.Deck.MotorOn, 200_000_000);
            Trs80MachineTests.Run(trs, 4_000_000);
            Type(trs, "CLS\rLIST\r");
            Trs80MachineTests.Run(trs, 4_000_000);

            Assert.Contains("10 PRINT \"TAPE WORKS\"", trs.Video.ReadText(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(tape);
        }
    }

    [LocalTrs80Fact(Rom13)]
    public void ResetButton_ShouldKeepTheBasicProgram()
    {
        Trs80Machine trs = BootToReady(Rom13);
        Type(trs, "10 REM SURVIVOR\r");

        trs.PressResetButton();
        Trs80MachineTests.Run(trs, 8_000_000);
        Type(trs, "CLS\rLIST\r");
        Trs80MachineTests.Run(trs, 4_000_000);

        Assert.Contains("10 REM SURVIVOR", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    [LocalTrs80Fact(Rom13, DosDisk)]
    public void NewDos80_ShouldBootFromDisk_ListItAndRunDiskBasic()
    {
        Trs80Machine trs = Create(Rom13);
        trs.Disk.Insert(LocalTrs80Files.Find(DosDisk)!);
        trs.PressResetButton();
        RunUntil(trs, () => trs.Video.ReadText().Contains("NEWDOS/80 READY", StringComparison.Ordinal), 40_000_000);
        Trs80MachineTests.Run(trs, 2_000_000);

        Type(trs, "DIR 0\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("SUPERZAP/CMD", StringComparison.Ordinal), 60_000_000);
        Trs80MachineTests.Run(trs, 10_000_000);

        Type(trs, "BASIC\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("DISK BASIC", StringComparison.Ordinal), 100_000_000);
        Trs80MachineTests.Run(trs, 10_000_000);
        Type(trs, "PRINT 6*7\r");
        Trs80MachineTests.Run(trs, 4_000_000);

        Assert.Contains(" 42", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    [LocalTrs80Fact(Rom13)]
    public void Level2WithoutExpansionInterface_ShouldRunBasicIn16Kb()
    {
        int without = FreeBasicMemory(ramKb: 16, expansionInterface: false);
        int with = FreeBasicMemory(ramKb: 48, expansionInterface: true);

        // 16 KB less what BASIC itself uses; the interface's 32 KB come on top, byte for byte.
        Assert.InRange(without, 15_000, 16 * 1024);
        Assert.Equal(32 * 1024, with - without);
    }

    private static int FreeBasicMemory(int ramKb, bool expansionInterface)
    {
        Trs80Machine trs = Trs80Machine.Create(
            File.ReadAllBytes(LocalTrs80Files.Find(Rom13)!), ramKb, expansionInterface: expansionInterface);
        Trs80MachineTests.Run(trs, 6_000_000);
        Queue(trs, "\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("READY", StringComparison.Ordinal), 60_000_000);
        Trs80MachineTests.Run(trs, 1_000_000);

        Type(trs, "PRINT MEM\r");
        Trs80MachineTests.Run(trs, 2_000_000);

        string[] lines = trs.Video.ReadText().Split('\n');
        int command = Array.FindLastIndex(lines, line => line.EndsWith("PRINT MEM", StringComparison.Ordinal));
        return int.Parse(lines[command + 1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [LocalTrs80Fact(Rom13, DosDisk)]
    public void NewDos80_BareDirShouldListDriveOne_OnceASecondDriveHasADisk()
    {
        // This diskette has system option AN=1: a DIR without a drive number means drive 1.
        string copy = Path.Combine(Path.GetTempPath(), $"newdos-b-{Guid.NewGuid():N}.jv1");
        File.Copy(LocalTrs80Files.Find(DosDisk)!, copy);
        try
        {
            Trs80Machine trs = Create(Rom13);
            trs.Disk.SetConnected(1, true);
            trs.Disk.Insert(LocalTrs80Files.Find(DosDisk)!);
            trs.Disk.Insert(copy, 1);
            trs.PressResetButton();
            RunUntil(trs, () => trs.Video.ReadText().Contains("NEWDOS/80 READY", StringComparison.Ordinal), 40_000_000);
            Trs80MachineTests.Run(trs, 2_000_000);

            Type(trs, "DIR\r");
            RunUntil(trs, () => trs.Video.ReadText().Contains("SUPERZAP/CMD", StringComparison.Ordinal), 60_000_000);

            Assert.Contains("DRIVE   1", trs.Video.ReadText(), StringComparison.Ordinal);
            Assert.DoesNotContain("DEVICE NOT AVAILABLE", trs.Video.ReadText(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    private static void BootAndEvaluate(string rom, string question, string banner)
    {
        Trs80Machine trs = Create(rom);
        Trs80MachineTests.Run(trs, 6_000_000);
        Assert.StartsWith(question, trs.Video.ReadText(), StringComparison.Ordinal);

        Queue(trs, "\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("READY", StringComparison.Ordinal), 40_000_000);
        Assert.Contains(banner, trs.Video.ReadText(), StringComparison.Ordinal);
        Trs80MachineTests.Run(trs, 1_000_000);

        Type(trs, "PRINT 6*7\r");
        Trs80MachineTests.Run(trs, 2_000_000);

        Assert.Contains(" 42", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    private static Trs80Machine Create(string rom) => Trs80Machine.Create(File.ReadAllBytes(LocalTrs80Files.Find(rom)!));

    // After "MEM SIZE?" the ROM tests all of RAM (about 3.5 million cycles with 48 KB) and sees no keys meanwhile.
    private static Trs80Machine BootToReady(string rom)
    {
        Trs80Machine trs = Create(rom);
        Trs80MachineTests.Run(trs, 6_000_000);
        Queue(trs, "\r");
        RunUntil(trs, () => trs.Video.ReadText().Contains("READY", StringComparison.Ordinal), 40_000_000);
        Trs80MachineTests.Run(trs, 1_000_000);
        return trs;
    }

    private static void Queue(Trs80Machine trs, string text)
    {
        foreach (char key in text)
        {
            Assert.True(trs.Keyboard.TryEnqueueInput(key));
        }
    }

    // Queues the whole text and runs until every key has been pressed and the ROM had time to react.
    private static void Type(Trs80Machine trs, string text)
    {
        Queue(trs, text);
        RunUntil(trs, () => trs.Keyboard.Pending.Count == 0, 100_000_000);
        Trs80MachineTests.Run(trs, 1_000_000);
    }

    private static void RunUntil(Trs80Machine trs, Func<bool> done, long maximumCycles)
    {
        // A first slice lets the program react, for example switch the cassette motor on.
        long executed = 0;
        do
        {
            Trs80MachineTests.Run(trs, 200_000);
            executed += 200_000;
        }
        while (!done() && executed < maximumCycles);

        Assert.True(done(), "Timed out:\n" + trs.Video.ReadText());
    }
}
