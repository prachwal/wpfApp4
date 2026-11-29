using System.IO;
using System.Text.RegularExpressions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

/// <summary>Where the CCGMS Future program and the real C64 ROMs come from; both are local, never in the repository.</summary>
internal static class CcgmsFiles
{
    private const string DefaultProgram = @"E:\emulators\rs232-terminals\ccgms-0.2\ccgms.prg";

    public static string ProgramPath => Environment.GetEnvironmentVariable("WPFAPP4_CCGMS_PRG") is { Length: > 0 } path
        ? path
        : DefaultProgram;

    public static string? SkipReason =>
        !File.Exists(ProgramPath) ? $"CCGMS Future program not found: {ProgramPath} (set WPFAPP4_CCGMS_PRG)."
        : FindRomDirectory() is null ? "Real C64 ROMs required: roms/c64."
        : null;

    private static string? FindRomDirectory()
    {
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            string candidate = Path.Combine(dir, "roms", "c64");
            if (File.Exists(Path.Combine(candidate, "c64-kernal.bin"))) return candidate;
        }

        return null;
    }
}

/// <summary>Skips the test when the CCGMS program or the real C64 ROMs are missing.</summary>
public sealed class CcgmsFactAttribute : FactAttribute
{
    public CcgmsFactAttribute() => Skip = CcgmsFiles.SkipReason;
}

/// <summary>Skips the theory when the CCGMS program or the real C64 ROMs are missing.</summary>
public sealed class CcgmsTheoryAttribute : TheoryAttribute
{
    public CcgmsTheoryAttribute() => Skip = CcgmsFiles.SkipReason;
}

/// <summary>
/// The terminal on the far end of the cable, counting the bytes the link has taken from it. The link asks for the next
/// byte only after the port accepted the previous one, so at most one byte is taken but not yet accepted.
/// </summary>
internal sealed class CountingTerminal : ISerialPeripheral, ISerialTextInput
{
    private readonly TerminalPeripheral _inner = new();

    public int Taken { get; private set; }

    public string Status => _inner.Status;

    public void Receive(byte value) => _inner.Receive(value);

    public bool Send(string text) => _inner.Send(text);

    public bool TryRead(out byte value)
    {
        if (!_inner.TryRead(out value)) return false;
        Taken++;
        return true;
    }

    public void Dispose() => _inner.Dispose();
}

internal sealed class CountingTerminalFactory(CountingTerminal terminal) : ISerialPeripheralFactory
{
    public string Id => "terminal";

    public string NameKey => "Serial_Device_Terminal";

    public ISerialPeripheral Create() => terminal;
}

/// <summary>A C64 with a serial interface, the CCGMS Future program loaded from disk, and a terminal on the cable.</summary>
internal sealed class CcgmsRig : IDisposable
{
    public const int MaxWaitFrames = 12_000;

    private readonly C64EmulatorSession _session = new();
    private readonly CountingTerminal _terminal = new();
    private readonly SerialLink _link;

    public CcgmsRig(C64SerialInterface serialInterface)
    {
        _session.SelectSerialInterface(serialInterface);
        _session.EnsureInitialized();
        _link = new SerialLink([new CountingTerminalFactory(_terminal)]);
        _session.SerialSocket.Link = _link;
        Assert.True(_link.Attach("terminal"));
        _link.Configure(new SerialLineSettings(2400), false);
    }

    public SerialLink Link => _link;

    public CountingTerminal Terminal => _terminal;

    public C64EmulatorSession Session => _session;

    public void Run(int frames)
    {
        for (int i = 0; i < frames; i++) _session.StepFrame();
    }

    /// <summary>
    /// The text screen with screen codes decoded. A menu's first letter is drawn in another code range, and is
    /// decoded to the same letter, so the text reads as the program shows it.
    /// </summary>
    public string Screen()
    {
        byte[] screen = _session.ReadMemory(0x0400, 1000);
        var lines = new List<string>();
        for (int row = 0; row < 25; row++)
        {
            var chars = new char[40];
            for (int col = 0; col < 40; col++)
            {
                int code = screen[row * 40 + col] & 0x7F;
                chars[col] = code is >= 1 and <= 26 ? (char)('A' + code - 1)
                    : code is >= 0x41 and <= 0x5A ? (char)code
                    : code is >= 32 and < 64 ? (char)code
                    : ' ';
            }

            lines.Add(new string(chars).TrimEnd());
        }

        return string.Join('\n', lines);
    }

    /// <summary>Steps frames until the condition holds; returns false after the bound.</summary>
    public bool WaitFor(Func<bool> condition, int maxFrames = MaxWaitFrames)
    {
        for (int i = 0; i <= maxFrames; i++)
        {
            if (condition()) return true;
            if (i < maxFrames) _session.StepFrame();
        }

        return false;
    }

    public bool WaitForScreen(string text, int maxFrames = MaxWaitFrames) =>
        WaitFor(() => Screen().Contains(text, StringComparison.OrdinalIgnoreCase), maxFrames);

    /// <summary>Inserts the program as a disk, loads it and starts it, then waits for the start screen.</summary>
    public void Boot()
    {
        _session.WithDiskDrive(disk => disk.Insert(CcgmsFiles.ProgramPath, writable: false));
        Run(200);
        _session.TypeAscii("LOAD\"*\",8,1\r");
        Run(3_000);
        _session.TypeAscii("RUN\r");
        Assert.True(WaitForScreen("MODE READY"), Screen());
    }

    /// <summary>
    /// Opens F7, presses M and B the given number of times (the first letter of each option cycles it), and leaves
    /// with RETURN. Each press waits so the screen is redrawn before the next one.
    /// </summary>
    public void SetModemAndBaud(int modemPresses, int baudPresses)
    {
        _session.SendKeyByte(136);
        Assert.True(WaitForScreen("DIALER/PARAMETERS"), Screen());
        for (int i = 0; i < modemPresses; i++)
        {
            _session.SendKeyByte((byte)'M');
            Run(120);
        }

        for (int i = 0; i < baudPresses; i++)
        {
            _session.SendKeyByte((byte)'B');
            Run(120);
        }

        _session.SendKeyByte(13);
        Assert.True(WaitFor(() => !Screen().Contains("DIALER/PARAM", StringComparison.Ordinal)), Screen());
    }

    /// <summary>Boots the program and sets the modem and the speed; the cable is then set to match.</summary>
    public void Start(int modemPresses, int baudPresses, int baud, bool rtsCts)
    {
        Boot();
        SetModemAndBaud(modemPresses, baudPresses);
        _link.Configure(new SerialLineSettings(baud), rtsCts);
    }

    public void Dispose()
    {
        _link.Dispose();
        _session.Dispose();
    }
}

public sealed class CcgmsTests
{
    public static TheoryData<C64SerialInterface, int, int, int, bool> Interfaces => new()
    {
        { C64SerialInterface.UserPort, 0, 0, 2400, false },
        { C64SerialInterface.Up9600, 1, 2, 9600, true },
        { C64SerialInterface.SwiftLinkDe, 2, 4, 38400, true },
    };

    [CcgmsFact]
    public void Ccgms_Starts()
    {
        using CcgmsRig rig = new(C64SerialInterface.UserPort);
        rig.Boot();
        Assert.Contains("MODE READY", rig.Screen(), StringComparison.Ordinal);
    }

    [CcgmsTheory]
    [MemberData(nameof(Interfaces))]
    public void Ccgms_TerminalRoundTrip(C64SerialInterface serialInterface, int modemPresses, int baudPresses, int baud, bool rtsCts)
    {
        using CcgmsRig rig = new(serialInterface);
        rig.Start(modemPresses, baudPresses, baud, rtsCts);

        // Typed text goes out of the program as it is typed; compare ignoring case (PETSCII or ASCII mode).
        rig.Session.TypeAscii("HELLO");
        Assert.True(rig.WaitFor(() => rig.Link.ReadTranscript().Contains("HELLO", StringComparison.OrdinalIgnoreCase)),
            $"transcript=[{rig.Link.ReadTranscript()}]\n{rig.Screen()}");

        Assert.True(rig.Link.Send("WORLD"));
        Assert.True(rig.WaitForScreen("WORLD"), rig.Screen());
    }

    /// <summary>The program at 2400 baud and the cable at 1200: the text must not come out readable.</summary>
    [CcgmsFact]
    public void Ccgms_WrongSpeed_GarblesTheText()
    {
        using CcgmsRig rig = new(C64SerialInterface.UserPort);
        rig.Start(0, 0, 2400, false);
        rig.Link.Configure(new SerialLineSettings(1200), false);

        Assert.True(rig.Link.Send("WORLD"));
        rig.Run(600);
        Assert.DoesNotContain("WORLD", rig.Screen(), StringComparison.OrdinalIgnoreCase);
    }

    [CcgmsTheory]
    [MemberData(nameof(Interfaces))]
    public void Ccgms_ReceivesOneKilobyteStream(C64SerialInterface serialInterface, int modemPresses, int baudPresses, int baud, bool rtsCts)
    {
        using CcgmsRig rig = new(serialInterface);
        rig.Start(modemPresses, baudPresses, baud, rtsCts);

        // 1 KB of numbered lines from the far end: the newest lines must arrive complete, and every byte must reach the port.
        string stream = string.Concat(Enumerable.Range(1, 31).Select(n => $"{n:D4} {new string('.', 27)}\r"));
        int takenBefore = rig.Terminal.Taken;
        Assert.True(rig.Link.Send(stream));

        // $029B is the write index that the program's SwiftLink NMI handler increments per stored byte, so its movement counts the bytes stored.
        byte previousEnd = rig.Session.ReadMemory(0x029B, 1)[0];
        int driverBytes = 0;
        bool taken = false;
        for (int i = 0; i < CcgmsRig.MaxWaitFrames && !taken; i++)
        {
            rig.Run(1);
            byte end = rig.Session.ReadMemory(0x029B, 1)[0];
            driverBytes += (byte)(end - previousEnd);
            previousEnd = end;
            taken = rig.Terminal.Taken == takenBefore + stream.Length;
        }

        Assert.True(taken, $"taken={rig.Terminal.Taken - takenBefore} of {stream.Length}\n{rig.Screen()}");
        Assert.True(rig.WaitForScreen("0031 " + new string('.', 27)), $"driver={driverBytes}\n{rig.Screen()}");
        string screen = rig.Screen();
        foreach (int n in new[] { 31, 30, 29 })
        {
            Assert.True(Regex.IsMatch(screen, $@"\b{n:D4} \.{{27}}"), $"driver={driverBytes}\n{screen}");
        }

        Assert.Equal(0, rig.Link.FramingErrors);
    }

    [CcgmsTheory]
    [MemberData(nameof(Interfaces))]
    public void Ccgms_KeyboardPasteReachesTheCable(C64SerialInterface serialInterface, int modemPresses, int baudPresses, int baud, bool rtsCts)
    {
        using CcgmsRig rig = new(serialInterface);
        rig.Start(modemPresses, baudPresses, baud, rtsCts);

        // 200 characters pasted from the keyboard must reach the far end exactly, letter for letter.
        string typed = string.Concat(Enumerable.Range(0, 200).Select(i => (char)('A' + i % 26)));
        rig.Session.TypeAscii(typed);
        Assert.True(rig.WaitFor(() => rig.Link.ReadTranscript().Length >= typed.Length),
            $"transcript=[{rig.Link.ReadTranscript()}]\n{rig.Screen()}");
        Assert.Equal(typed, rig.Link.ReadTranscript(), ignoreCase: true);
    }
}
