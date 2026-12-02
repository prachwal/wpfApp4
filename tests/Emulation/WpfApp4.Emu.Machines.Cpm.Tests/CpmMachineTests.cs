using System.Text;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Terminal;

namespace WpfApp4.Emu.Machines.Cpm.Tests;

/// <summary>One CP/M computer with a captured terminal, a key queue and a temporary drive A:.</summary>
internal sealed class CpmHost : IDisposable
{
    private readonly Queue<byte> _keys = new();
    private readonly List<byte> _printer = [];

    public CpmHost(string profileId = "cpm-8080", bool printerConnected = true)
    {
        Drive = Directory.CreateTempSubdirectory("cpm-drive").FullName;
        Cpm = CpmMachine.Create(CpmProfile.FindById(profileId)!, Receive, () => _keys.TryDequeue(out byte key) ? key : null, Drive,
            printerConnected ? _printer.Add : null);
    }

    public string Drive { get; }

    public CpmMachine Cpm { get; }

    public StringBuilder Output { get; } = new();

    public IReadOnlyList<byte> Printer => _printer;

    public TextScreen Screen { get; } = new();

    public IDebuggableCpu Cpu => (IDebuggableCpu)Cpm.Machine.Cpu;

    public byte Memory(int address) => Cpm.Machine.Bus.Read((uint)address);

    public void Poke(int address, params byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            Cpm.Machine.Bus.Write((uint)(address + i), bytes[i]);
        }
    }

    public void Type(string text)
    {
        foreach (byte key in Encoding.ASCII.GetBytes(text))
        {
            _keys.Enqueue(key);
        }
    }

    public void Run(long cycles = 200_000) => Cpm.Machine.Run(cycles, CancellationToken.None);

    /// <summary>Loads the program, runs it and returns what it printed.</summary>
    public string RunProgram(byte[] program, long cycles = 200_000)
    {
        Cpm.StartProgram(program);
        Output.Clear();
        Run(cycles);
        return Output.ToString();
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(Drive, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Drive, recursive: true);
    }

    private void Receive(byte value)
    {
        _ = Output.Append((char)value);
        Screen.Write(value);
    }
}

public sealed class CpmMachineTests
{
    private static readonly byte[] Hello =
    [
        0x0E, 0x09,             // MVI C,9
        0x11, 0x09, 0x01,       // LXI D,0109h
        0xCD, 0x05, 0x00,       // CALL 0005h
        0xC7,                   // RST 0
        (byte)'H', (byte)'e', (byte)'l', (byte)'l', (byte)'o', (byte)'$',
    ];

    [Theory]
    [InlineData("cpm-8080", "Intel 8080")]
    [InlineData("cpm-z80", "Zilog Z80")]
    public void ColdStart_ShouldShowBannerAndPrompt(string profileId, string cpu)
    {
        using CpmHost host = new(profileId);

        host.Run();

        Assert.Equal($"WpfApp4 CP/M-lite 2.2 ({cpu})\nA>", host.Screen.ReadText());
        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Theory]
    [InlineData("cpm-8080")]
    [InlineData("cpm-z80")]
    public void Program_ShouldRunAndReturnToThePrompt(string profileId)
    {
        using CpmHost host = new(profileId);

        string output = host.RunProgram(Hello);

        Assert.Equal("Hello\r\nA>", output);
        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Fact]
    public void ListOutput_ShouldSendTheCharacterToThePrinter()
    {
        using CpmHost host = new();

        _ = host.RunProgram([0x0E, 0x05, 0x1E, (byte)'A', 0xCD, 0x05, 0x00, 0xC7]);

        Assert.Equal([(byte)'A'], host.Printer);
    }

    [Fact]
    public void ListOutputWithoutPrinter_ShouldBeDiscardedAndProgramShouldReturn()
    {
        using CpmHost host = new(printerConnected: false);

        string output = host.RunProgram([0x0E, 0x05, 0x1E, (byte)'A', 0xCD, 0x05, 0x00, 0xC7]);

        Assert.Empty(host.Printer);
        Assert.EndsWith("A>", output, StringComparison.Ordinal);
    }

    [Fact]
    public void PunchOutput_ShouldRemainDisconnected()
    {
        using CpmHost host = new();

        _ = host.RunProgram([0x0E, 0x04, 0x1E, (byte)'A', 0xCD, 0x05, 0x00, 0xC7]);

        Assert.Empty(host.Printer);
    }

    [Fact]
    public void ControlP_ShouldToggleConsoleEchoToTheListDevice()
    {
        using CpmHost host = new();
        host.Type("\u0010A\u0010B");
        byte[] program =
        [
            0x0E, 0x01, 0xCD, 0x05, 0x00,       // console input; CTRL-P enables echo, then reads A
            0x0E, 0x02, 0x1E, (byte)'X', 0xCD, 0x05, 0x00, // console output
            0x0E, 0x01, 0xCD, 0x05, 0x00,       // CTRL-P disables echo, then reads B
            0x0E, 0x02, 0x1E, (byte)'Y', 0xCD, 0x05, 0x00,
            0xC7,
        ];

        _ = host.RunProgram(program);

        Assert.Equal("AX", Encoding.ASCII.GetString([.. host.Printer]));
    }

    [Fact]
    public void ControlPState_ShouldBeRestoredWithBdosState()
    {
        using CpmHost host = new();
        host.Run();
        host.Type("\x10");
        host.Run();
        CpmBdosState state = host.Cpm.Bdos.CaptureState();

        Assert.True(state.PrinterEcho);
        host.Cpm.Bdos.RestoreState(state with { PrinterEcho = false });
        Assert.False(host.Cpm.Bdos.CaptureState().PrinterEcho);
    }

    [Fact]
    public void Program_ShouldReturnWithPlainRet()
    {
        using CpmHost host = new();

        _ = host.RunProgram([0xC9]);

        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Fact]
    public void PageZero_ShouldPointProgramsToTheBdos()
    {
        using CpmHost host = new();

        // LHLD 0006h / CALL through it: C=2, E='X' / RST 0
        string output = host.RunProgram([0x0E, 0x02, 0x1E, (byte)'X', 0xCD, 0x00, 0xF0, 0xC7]);

        Assert.StartsWith("X", output, StringComparison.Ordinal);
        Assert.Equal(CpmMachine.BdosAddress, host.Memory(6) | (host.Memory(7) << 8));
    }

    [Fact]
    public void PromptAfterAProgramLoadedAtThePrompt_ShouldStartOnANewLine()
    {
        using CpmHost host = new();
        host.Run();

        host.Cpm.StartProgram([0xC9]); // loaded by the host while "A>" is on the screen; prints nothing
        host.Run();

        Assert.Equal("WpfApp4 CP/M-lite 2.2 (Intel 8080)\nA>\nA>", host.Screen.ReadText());
    }

    [Fact]
    public void CommandLine_ShouldRunComFileFromDriveWithItsArguments()
    {
        using CpmHost host = new();
        File.WriteAllBytes(Path.Combine(host.Drive, "HELLO.COM"), Hello);
        host.Run();

        host.Type("hello one.txt *.dat\r");
        host.Run();

        Assert.Contains("Hello", host.Screen.ReadText(), StringComparison.Ordinal);
        Assert.Equal(" ONE.TXT *.DAT", Encoding.ASCII.GetString(Enumerable.Range(0, host.Memory(0x80)).Select(i => host.Memory(0x81 + i)).ToArray()));
        Assert.Equal("ONE     TXT", Encoding.ASCII.GetString(Enumerable.Range(0x5D, 11).Select(host.Memory).ToArray()));
        Assert.Equal("????????DAT", Encoding.ASCII.GetString(Enumerable.Range(0x6D, 11).Select(host.Memory).ToArray()));
    }

    [Fact]
    public void CommandLine_ShouldListAndTypeFiles()
    {
        using CpmHost host = new();
        File.WriteAllText(Path.Combine(host.Drive, "NOTE.TXT"), "first line\r\nsecond\u001Ahidden");
        File.WriteAllText(Path.Combine(host.Drive, "not-a-cpm-name.txt"), "x");

        host.Type("dir\rtype note.txt\r");
        host.Run();
        host.Run();

        string screen = host.Screen.ReadText();
        Assert.Contains("A: NOTE     TXT", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT-A", screen, StringComparison.Ordinal);
        Assert.Contains("first line\nsecond\nA>", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", screen, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nothing\r", "NOTHING?")]
    [InlineData("type ..\\secret\r", "..\\SECRET?")]
    [InlineData("..\\secret\r", "..\\SECRET?")]
    [InlineData("type con\r", "CON?")]
    [InlineData("dir *.zzz\r", "No file")]
    public void CommandLine_ShouldRefuseUnknownAndUnsafeNames(string command, string answer)
    {
        using CpmHost host = new();
        host.Run();

        host.Type(command);
        host.Run();

        Assert.Contains(answer, host.Screen.ReadText(), StringComparison.Ordinal);
        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Fact]
    public void Bdos_ShouldReadLineAndEcho()
    {
        using CpmHost host = new();
        host.Poke(0x0200, 8);
        host.Type("AB\r");

        string output = host.RunProgram([0x0E, 0x0A, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, 0xC7]);

        Assert.Equal("AB\r\nA>", output);
        Assert.Equal(2, host.Memory(0x0201));
        Assert.Equal((byte)'A', host.Memory(0x0202));
        Assert.Equal((byte)'B', host.Memory(0x0203));
    }

    [Fact]
    public void Bdos_ShouldReportInputStatusAndReturnTheCharacter()
    {
        using CpmHost host = new();
        host.Type("Q");
        // 11: status -> store at 0200h; 1: read -> store at 0201h
        byte[] program = [0x0E, 0x0B, 0xCD, 0x05, 0x00, 0x32, 0x00, 0x02, 0x0E, 0x01, 0xCD, 0x05, 0x00, 0x32, 0x01, 0x02, 0xC7];

        _ = host.RunProgram(program);

        Assert.Equal(0xFF, host.Memory(0x0200));
        Assert.Equal((byte)'Q', host.Memory(0x0201));
    }

    [Fact]
    public void Bdos_ShouldEndProgramThatNeedsAMissingCall_WithoutStoppingTheMachine()
    {
        using CpmHost host = new();

        string output = host.RunProgram([0x0E, 0x21, 0xCD, 0x05, 0x00, 0xC3, 0x05, 0x01]); // 33: random read, then loop

        Assert.Contains("BDOS function 33 is not supported", output, StringComparison.Ordinal);
        Assert.Equal(33, host.Cpm.Bdos.LastUnsupportedFunction);
        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Fact]
    public void Bdos_ShouldSurviveAStringWithoutTerminator()
    {
        using CpmHost host = new();

        _ = host.RunProgram([0x0E, 0x09, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, 0xC7], 2_000_000);

        Assert.True(host.Cpm.IsAtPrompt);
    }

    [Theory]
    [InlineData("cpm-8080")]
    [InlineData("cpm-z80")]
    public void Bdos_ShouldWriteSearchReadAndDeleteAFileThroughItsControlBlock(string profileId)
    {
        using CpmHost host = new(profileId);
        byte[] contents = [.. Enumerable.Range(0, 128).Select(i => (byte)(i ^ 0x5A))];

        // StartProgram clears page zero, so the data to write lives at 0300h and the DMA address points there.
        byte[] program =
        [
            0x0E, 0x20, 0x1E, 0x03, 0xCD, 0x05, 0x00,       // select user 3
            0x0E, 0x16, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, // make OUTPUT.TXT
            0x0E, 0x1A, 0x11, 0x00, 0x03, 0xCD, 0x05, 0x00, // DMA = 0300h
            0x0E, 0x15, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, // write record
            0x0E, 0x10, 0xCD, 0x05, 0x00,                   // close
            0x0E, 0x0F, 0xCD, 0x05, 0x00,                   // open
            0x0E, 0x1A, 0x11, 0x00, 0x04, 0xCD, 0x05, 0x00, // DMA = 0400h
            0x0E, 0x14, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, // read record
            0x0E, 0x1A, 0x11, 0x00, 0x05, 0xCD, 0x05, 0x00, // DMA = 0500h
            0x0E, 0x11, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, // search first
            0x0E, 0x13, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, // delete
            0x32, 0x00, 0x06, 0xC7,                         // keep the status; warm boot
        ];
        host.Poke(0x0200, [0, .. "OUTPUT  TXT"u8]);
        host.Poke(0x0300, contents);

        _ = host.RunProgram(program);

        Assert.Equal(0, host.Memory(0x0600));
        Assert.Equal(contents, Enumerable.Range(0, 128).Select(i => host.Memory(0x0400 + i)).ToArray());
        Assert.Equal("OUTPUT  TXT", Encoding.ASCII.GetString(Enumerable.Range(0x0501, 11).Select(host.Memory).ToArray()));
        Assert.False(File.Exists(Path.Combine(host.Drive, "USER03", "OUTPUT.TXT")));
        Assert.True(Directory.Exists(Path.Combine(host.Drive, "USER03")));
    }

    [Theory]
    [InlineData("NEW     TXT", false, false, 0x00, "NEW.TXT")]
    [InlineData("NEW     TXT", true, false, 0xFF, "OLD.TXT")]  // protected drive
    [InlineData("NEW     TXT", false, true, 0xFF, "OLD.TXT")]  // the new name is taken
    [InlineData("CON     TXT", false, false, 0xFF, "OLD.TXT")] // a Windows device
    [InlineData("N??     TXT", false, false, 0xFF, "OLD.TXT")] // no wildcards
    public void Bdos_ShouldRenameAFile(string newName, bool isProtected, bool targetExists, int status, string expected)
    {
        using CpmHost host = new();
        File.WriteAllText(Path.Combine(host.Drive, "OLD.TXT"), "old");
        if (targetExists)
        {
            File.WriteAllText(Path.Combine(host.Drive, "NEW.TXT"), "keep");
        }

        host.Cpm.Bdos.HostWriteProtected = isProtected;
        // The rename control block holds the old name at offset 0 and the new one at offset 16.
        host.Poke(0x0200, [0, .. "OLD     TXT"u8, 0, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(newName)]);

        _ = host.RunProgram([0x0E, 0x17, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, 0x32, 0x00, 0x03, 0xC7]);

        Assert.Equal(status, host.Memory(0x0300));
        Assert.Equal("old", File.ReadAllText(Path.Combine(host.Drive, expected)));
        if (targetExists)
        {
            Assert.Equal("keep", File.ReadAllText(Path.Combine(host.Drive, "NEW.TXT")));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bdos_ShouldNotCreateFilesOnAProtectedDrive(bool byTheUser)
    {
        using CpmHost host = new();
        host.Cpm.Bdos.HostWriteProtected = byTheUser;
        byte[] protect = byTheUser ? [] : [0x0E, 0x1C, 0xCD, 0x05, 0x00];
        host.Poke(0x0200, [0, .. "LOCKED  TXT"u8]);

        _ = host.RunProgram([.. protect, 0x0E, 0x16, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, 0x32, 0x00, 0x03, 0xC7]);

        Assert.Equal(0xFF, host.Memory(0x0300));
        Assert.False(File.Exists(Path.Combine(host.Drive, "LOCKED.TXT")));
    }

    [Theory]
    [InlineData("CON     TXT")]
    [InlineData("..      TXT")]
    [InlineData("A\\B     TXT")]
    public void Bdos_ShouldRefuseNamesThatLeaveTheDriveOrReachDevices(string name)
    {
        using CpmHost host = new();
        host.Poke(0x0200, [0, .. Encoding.ASCII.GetBytes(name)]);

        _ = host.RunProgram([0x0E, 0x16, 0x11, 0x00, 0x02, 0xCD, 0x05, 0x00, 0x32, 0x00, 0x03, 0xC7]);

        Assert.Equal(0xFF, host.Memory(0x0300));
        Assert.Empty(Directory.EnumerateFileSystemEntries(host.Drive));
    }

    [Fact]
    public void Bdos_ShouldExposeDiskParameterBlockAndAllocationVector()
    {
        using CpmHost host = new();
        File.WriteAllBytes(Path.Combine(host.Drive, "ONE.BIN"), new byte[10]);

        _ = host.RunProgram([0x0E, 0x1F, 0xCD, 0x05, 0x00, 0x22, 0x00, 0x02, 0x0E, 0x1B, 0xCD, 0x05, 0x00, 0x22, 0x02, 0x02, 0xC7]);

        Assert.Equal(0xF100, host.Memory(0x0200) | (host.Memory(0x0201) << 8));
        Assert.Equal(0xF200, host.Memory(0x0202) | (host.Memory(0x0203) << 8));
        Assert.Equal(0xC4, host.Memory(0xF200));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(CpmMachine.MaximumProgramSize + 1)]
    public void StartProgram_ShouldRejectImagesThatDoNotFit(int length)
    {
        using CpmHost host = new();

        Assert.Throws<ArgumentException>(() => host.Cpm.StartProgram(new byte[length]));
    }

    [Fact]
    public void States_ShouldRoundTripAndRejectBrokenValues()
    {
        using CpmHost host = new();
        host.Run();
        host.Type("DI");
        host.Run();

        CpmCommandState command = host.Cpm.CaptureCommandState();
        CpmBdosState bdos = host.Cpm.Bdos.CaptureState();

        Assert.Equal(new CpmCommandState("DI", true), command);
        host.Cpm.Bdos.RestoreState(bdos);
        Assert.Throws<InvalidDataException>(() => host.Cpm.Bdos.RestoreState(bdos with { CurrentUser = 16 }));
        Assert.Throws<InvalidDataException>(() => host.Cpm.RestoreCommandState(command with { Line = new string('A', 200) }));
    }
}
