namespace WpfApp4.Emu.Machines.Apple1.Tests;

/// <summary>Skipped unless the user has put the ROM images in the ignored <c>roms/apple1</c> folder.</summary>
public sealed class LocalRomFactAttribute : FactAttribute
{
    public LocalRomFactAttribute(params string[] files)
    {
        string[] missing = [.. files.Where(file => LocalRoms.Find(file) is null)];
        if (missing.Length > 0)
        {
            Skip = "Local ROM required: roms/apple1/" + string.Join(", ", missing);
        }
    }
}

internal static class LocalRoms
{
    public static string? Find(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "apple1", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static byte[] Read(string fileName) => File.ReadAllBytes(Find(fileName)!);
}

public sealed class Apple1RealRomTests
{
    private const string Woz = "apple1-woz.rom";
    private const string Basic = "apple1-integer-basic.rom";
    private const string Prom = "apple1-aci.rom";
    private const string Krusader = "apple1-krusader.rom";

    [LocalRomFact(Woz)]
    public void WozMonitor_ShouldShowPromptAndDumpMemory()
    {
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(LocalRoms.Read(Woz)));
        Apple1MachineTests.Run(apple, 500_000);
        Assert.Equal("\\", apple.Terminal.ReadText());

        // Store four bytes, then examine them: the classic first steps from the manual.
        Apple1MachineTests.Type(apple, "300: A9 42 8D 00\r300.303\r");
        Apple1MachineTests.Run(apple, 2_000_000);

        Assert.Contains("0300: A9 42 8D 00", apple.Terminal.ReadText(), StringComparison.Ordinal);
    }

    [LocalRomFact(Woz, Basic)]
    public void IntegerBasic_ShouldRunPastedListing()
    {
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(LocalRoms.Read(Woz), LocalRoms.Read(Basic)));
        Apple1MachineTests.Run(apple, 500_000);
        Apple1MachineTests.Type(apple, "E000R\r");
        Apple1MachineTests.Run(apple, 2_000_000);

        // Pasted at once, as the host does: the terminal hands out the next key only after the last one was read.
        foreach (byte value in "10 PRINT 6*7\r20 END\rRUN\r"u8)
        {
            Assert.True(apple.Terminal.TryEnqueueInput(value));
        }

        Apple1MachineTests.Run(apple, 8_000_000);

        Assert.Contains("42", apple.Terminal.ReadText(), StringComparison.Ordinal);
    }

    [LocalRomFact(Krusader)]
    public void Krusader_ShouldEditAssembleAndRunAProgram()
    {
        // The assembler keeps its source from $2000, so it needs a memory card: 16 KB or more.
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(LocalRoms.Read(Krusader)), ramKb: 16);
        Apple1MachineTests.Run(apple, 1_000_000);

        Apple1MachineTests.Type(apple, "F000R\r", 200_000);
        Apple1MachineTests.Run(apple, 3_000_000);
        Assert.Contains("KRUSADER 1.3", apple.Terminal.ReadText(), StringComparison.Ordinal);

        // New source, three instructions, Escape ends the editor; then assemble and run.
        foreach (string command in new[] { "N\r", " LDA #$C1\r", " JSR $FFEF\r", " RTS\r", "\u001B", "A\r", "R $0300\r" })
        {
            Apple1MachineTests.Type(apple, command, 200_000);
            Apple1MachineTests.Run(apple, 3_000_000);
        }

        Assert.Contains("0300-0305", apple.Terminal.ReadText(), StringComparison.Ordinal);
        Assert.Contains("R $0300\nA\n", apple.Terminal.ReadText(), StringComparison.Ordinal);
    }

    [LocalRomFact(Woz, Prom)]
    public void CassetteInterface_ShouldSaveAndReloadMemoryThroughWozCommands()
    {
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(LocalRoms.Read(Woz), CassetteProm: LocalRoms.Read(Prom)));
        string path = Apple1MachineTests.TempWav();
        byte[] expected = [0xA9, 0x42, 0x8D, 0x00];
        try
        {
            Apple1MachineTests.Run(apple, 500_000);
            for (int i = 0; i < expected.Length; i++)
            {
                apple.Machine.Bus.Write((uint)(0x0300 + i), expected[i]);
            }

            Apple1MachineTests.Type(apple, "C100R\r");
            Apple1MachineTests.Type(apple, "300.303W");
            apple.Cassette.Insert(path, writable: true);
            apple.Cassette.Record();
            Apple1MachineTests.Type(apple, "\r");
            Apple1MachineTests.Run(apple, 13_000_000);
            apple.Cassette.Stop();

            for (int i = 0; i < expected.Length; i++)
            {
                apple.Machine.Bus.Write((uint)(0x0300 + i), 0);
            }

            apple.Cassette.Insert(path, writable: false);
            Apple1MachineTests.Type(apple, "C100R\r");
            Apple1MachineTests.Type(apple, "300.303R");
            apple.Cassette.Play();
            Apple1MachineTests.Type(apple, "\r");
            Apple1MachineTests.Run(apple, 13_000_000);

            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], apple.Machine.Bus.Read((uint)(0x0300 + i)));
            }
        }
        finally
        {
            apple.Cassette.Eject();
            File.Delete(path);
        }
    }
}
