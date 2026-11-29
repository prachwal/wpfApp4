using System.Globalization;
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

    /// <param name="peripheral">The device to plug in; null plugs in the counting terminal.</param>
    public CcgmsRig(C64SerialInterface serialInterface, ISerialPeripheralFactory? peripheral = null)
    {
        _session.SelectSerialInterface(serialInterface);
        _session.EnsureInitialized();
        List<ISerialPeripheralFactory> factories = [new CountingTerminalFactory(_terminal)];
        if (peripheral is not null) factories.Add(peripheral);
        _link = new SerialLink(factories);
        _session.SerialSocket.Link = _link;
        Assert.True(_link.Attach(peripheral?.Id ?? "terminal"));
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
    public string Screen() => string.Join('\n', ScreenRows());

    /// <summary>The 25 text rows, trimmed, with the same decoding as <see cref="Screen"/>.</summary>
    public string[] ScreenRows()
    {
        byte[] screen = _session.ReadMemory(0x0400, 1000);
        var lines = new string[25];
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

            lines[row] = new string(chars).TrimEnd();
        }

        return lines;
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
    private const int ProbeAttempts = 40;
    private const int ProbeWaitFrames = 150;
    private static readonly Regex CompleteStreamLine = new(@"^([0-9]{4}) \.{27}$");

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

        // The program hears nothing until its receive interrupt is on: on the user port that is CCGMS's FLAG NMI, enabled
        // about 35 frames of data after the test starts sending. So a probe is repeated until the program echoes it in full.
        // From then on the program is listening, and the stream below must lose no byte from its first one.
        int probeBytes = 0;
        bool listening = false;
        for (int attempt = 0; attempt < ProbeAttempts && !listening; attempt++)
        {
            Assert.True(rig.Link.Send("PROBE\r"));
            probeBytes += 6;
            listening = rig.WaitForScreen("PROBE", ProbeWaitFrames);
        }

        Assert.True(listening, rig.Screen());
        Assert.True(rig.WaitFor(() => rig.Terminal.Taken == probeBytes), rig.Screen());

        // 1 KB of numbered lines (31 lines, 1023 bytes). Each line is a fixed 33-byte pattern, so a wrong or missing byte shows.
        string stream = string.Concat(Enumerable.Range(1, 31).Select(n => $"{n:D4} {new string('.', 27)}\r"));
        Assert.Equal(1023, stream.Length);
        Assert.True(rig.Link.Send(stream));
        int takenTarget = probeBytes + stream.Length;

        // Lines scroll off the 25-row screen, so every frame is checked: a line that shows complete at any moment counts
        // as received. The CR that ends a line is not drawn; its effect is the next line starting on a new row.
        var complete = new HashSet<int>();
        for (int frame = 0; ; frame++)
        {
            foreach (string row in rig.ScreenRows())
            {
                Match line = CompleteStreamLine.Match(row);
                if (line.Success) complete.Add(int.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture));
            }

            bool allSeen = Enumerable.Range(1, 31).All(complete.Contains);
            if ((allSeen && rig.Terminal.Taken == takenTarget) || frame >= CcgmsRig.MaxWaitFrames) break;
            rig.Run(1);
        }

        // All 1023 bytes left the far end (the counting terminal took them) ...
        Assert.True(rig.Terminal.Taken == takenTarget, $"taken={rig.Terminal.Taken - probeBytes} of {stream.Length}\n{rig.Screen()}");

        // ... and every line 0001..0031 was seen complete on the screen at some frame: no byte of the stream was lost.
        Assert.True(Enumerable.Range(1, 31).All(complete.Contains),
            $"never complete: {string.Join(',', Enumerable.Range(1, 31).Where(n => !complete.Contains(n)))}\n{rig.Screen()}");

        // The screen is read between frames, which can fall in the middle of a scroll (the KERNAL copies rows one at a
        // time, so a row can show twice for a moment). The visible check therefore waits for 10 frames without change.
        string[] settled = rig.ScreenRows();
        for (int frame = 0, still = 0; still < 10 && frame < CcgmsRig.MaxWaitFrames; frame++)
        {
            rig.Run(1);
            string[] now = rig.ScreenRows();
            still = now.SequenceEqual(settled) ? still + 1 : 0;
            settled = now;
        }

        // What is still visible must be whole: every numbered row is exact, and the visible numbers run in order up to 0031.
        string[] numbered = settled.Where(row => Regex.IsMatch(row, "^[0-9]{4} ")).ToArray();
        foreach (string row in numbered)
        {
            Assert.True(CompleteStreamLine.IsMatch(row), $"incomplete line on screen: [{row}]\n{rig.Screen()}");
        }

        Assert.True(numbered.Length >= 3, rig.Screen());
        int[] visible = numbered.Select(row => int.Parse(row[..4], CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(31, visible[^1]);
        Assert.True(visible.Zip(visible.Skip(1)).All(pair => pair.Second == pair.First + 1), $"visible lines not in order: {string.Join(',', visible)}\n{rig.Screen()}");

        Assert.Equal(0, rig.Link.FramingErrors);
    }

    [CcgmsFact]
    public void HangUp_DropsDtr()
    {
        // The modem is the existing ModemPeripheral (number 100 is its echo service). Disconnect drops DTR, which hangs up.
        using CcgmsRig rig = new(C64SerialInterface.UserPort, new ModemPeripheralFactory(allowNetwork: false));
        rig.Start(0, 0, 2400, false);
        Assert.Equal("AT", rig.Link.Status);

        rig.Session.TypeAscii("ATDT100\r");
        Assert.True(rig.WaitFor(() => rig.Link.Status.StartsWith("CONNECT", StringComparison.Ordinal)), $"status={rig.Link.Status}\n{rig.Screen()}");
        Assert.NotEqual("AT", rig.Link.Status);

        rig.Session.TypeAscii("HELLO");
        Assert.True(rig.WaitForScreen("HELLO"), $"status={rig.Link.Status}\n{rig.Screen()}");

        // C= + RUN/STOP: the C= key is matrix row 7, column 5; RUN/STOP is row 7, column 7. Both are held together.
        rig.Session.SetMatrixKey(7, 5, true);
        rig.Session.SetMatrixKey(7, 7, true);
        rig.Run(30);
        rig.Session.SetMatrixKey(7, 7, false);
        rig.Session.SetMatrixKey(7, 5, false);

        Assert.True(rig.WaitFor(() => rig.Link.Status == "AT"), $"status={rig.Link.Status}\n{rig.Screen()}");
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
