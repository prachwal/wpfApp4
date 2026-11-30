using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

/// <summary>Where the CCGMS Future program and the real C64 ROMs come from; both are local, never in the repository.</summary>
internal static class CcgmsFiles
{
    private const string DefaultProgram = @"E:\emulators\rs232-terminals\ccgms-0.2\ccgms.prg";

    /// <summary>SHA-256 of the CCGMS Future 0.2 build the screen texts in these tests were written against.</summary>
    private const string DefaultProgramSha256 = "33994E835A0C6F3B7B805B0FE97A921266F2F0576B89EA9622887CC2AE92FDE5";

    private static string? ExplicitProgram => Environment.GetEnvironmentVariable("WPFAPP4_CCGMS_PRG") is { Length: > 0 } path ? path : null;

    public static string ProgramPath => ExplicitProgram ?? DefaultProgram;

    public static string? SkipReason
    {
        get
        {
            if (!File.Exists(ProgramPath)) return $"CCGMS Future program not found: {ProgramPath} (set WPFAPP4_CCGMS_PRG).";
            if (ExplicitProgram is null)
            {
                // The default path is a local copy of unknown origin: only the build the tests were written for is run.
                string actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(DefaultProgram)));
                if (actual != DefaultProgramSha256)
                {
                    return $"{DefaultProgram} is not the CCGMS Future 0.2 build the tests expect (SHA-256 {actual}, expected {DefaultProgramSha256}). Set WPFAPP4_CCGMS_PRG to run another build.";
                }
            }

            return FindRomDirectory() is null ? "Real C64 ROMs required: roms/c64." : null;
        }
    }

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

/// <summary>
/// The far end of an XMODEM download in checksum mode: 128-byte blocks, each SOH, number, complement, data, sum. It sends
/// the next block after a NAK, goes on after an ACK, and ends with EOT. Only the protocol is modeled; no CCGMS code is used.
/// </summary>
internal sealed class XmodemSender(byte[] data) : ISerialPeripheral
{
    private const byte Soh = 0x01, Eot = 0x04, Ack = 0x06, Nak = 0x15;
    private const int BlockSize = 128;
    private readonly Lock _gate = new();
    private readonly Queue<byte> _out = new();
    private int _block;
    private bool _eotSent;

    /// <summary>True once the receiver has acknowledged the end of the transfer.</summary>
    public bool Finished { get; private set; }

    public string Status => Finished ? "XMODEM: sent" : $"XMODEM: block {_block + 1}, received {_received} bytes ({_naks} NAK, {_acks} ACK), last 0x{_last:X2}";

    private int _received, _naks, _acks;
    private byte _last;

    public void Receive(byte value)
    {
        lock (_gate)
        {
            _received++;
            _last = value;
            if (value == Nak) _naks++;
            if (value == Ack) _acks++;
            if (Finished) return;
            if (value == Ack && _eotSent)
            {
                Finished = true;
                return;
            }

            if (value == Ack) _block++;
            else if (value != Nak || _out.Count > 0) return;
            if (_block * BlockSize >= data.Length)
            {
                _out.Enqueue(Eot);
                _eotSent = true;
                return;
            }

            byte number = (byte)(_block + 1);
            _out.Enqueue(Soh);
            _out.Enqueue(number);
            _out.Enqueue((byte)(255 - number));
            byte sum = 0;
            for (int i = 0; i < BlockSize; i++)
            {
                byte datum = data[_block * BlockSize + i];
                _out.Enqueue(datum);
                sum += datum;
            }

            _out.Enqueue(sum);
        }
    }

    public bool TryRead(out byte value)
    {
        lock (_gate) return _out.TryDequeue(out value);
    }

    public void Dispose()
    {
    }
}

internal sealed class XmodemSenderFactory(XmodemSender sender) : ISerialPeripheralFactory
{
    public string Id => "xmodem";

    public string NameKey => "Serial_Device_Terminal";

    public ISerialPeripheral Create() => sender;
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
    public void SetModemAndBaud(int modemPresses, int baudPresses, int protocolPresses = 0)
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

        for (int i = 0; i < protocolPresses; i++)
        {
            _session.SendKeyByte((byte)'P');
            Run(120);
        }

        _session.SendKeyByte(13);

        // The menu is closed when its last line ("PRESS <RETURN> TO ABORT.") is gone. The start screen also lists
        // "DIALER/PARAMS", so that is not a sign of the menu being closed. The start screen's last line ("C=F7 SCREEN TO
        // BUFF.") must be drawn too, so the check does not pass while the screen is only partly redrawn.
        Assert.True(WaitFor(() => !Screen().Contains("PRESS <RETURN>", StringComparison.Ordinal)
            && Screen().Contains("C=F7 SCREEN TO BUFF.", StringComparison.Ordinal)), Screen());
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

    /// <summary>
    /// Repeats a probe until the program echoes it, so the program is known to be listening. Returns the probe bytes sent.
    /// The program hears nothing until its receive interrupt is on: on the user port that is CCGMS's FLAG NMI, enabled
    /// about 35 frames of data after the test starts sending. From then on the program is listening.
    /// </summary>
    private static int ProbeUntilListening(CcgmsRig rig)
    {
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
        return probeBytes;
    }

    /// <summary>The program at 2400 baud and the cable at 1200: the text must not come out readable.</summary>
    [CcgmsFact]
    public void Ccgms_WrongSpeed_GarblesTheText()
    {
        using CcgmsRig rig = new(C64SerialInterface.UserPort);
        rig.Start(0, 0, 2400, false);

        // Positive control: at the right speed the program is listening, so the failure below is the speed alone.
        ProbeUntilListening(rig);

        // Let the probe finish arriving, then check the screen is stable while idle at the right speed. Without this
        // control, a screen change after the send could be the probe's last bytes or CCGMS's own activity.
        rig.Run(60);
        string before = rig.Screen();
        rig.Run(600);
        string idle = rig.Screen();
        Assert.True(before == idle, $"the screen changed while idle at 2400 baud\nbefore:\n{before}\nafter:\n{idle}");

        // Switch the cable to 1200 and send. The screen must then change (something arrived, garbled) without WORLD.
        rig.Link.Configure(new SerialLineSettings(1200), false);
        Assert.True(rig.Link.Send("WORLD"));
        rig.Run(600);

        string garbled = rig.Screen();
        Assert.False(garbled.Contains("WORLD", StringComparison.OrdinalIgnoreCase), $"WORLD read at 1200 baud\n{garbled}");
        Assert.True(before != garbled, $"the screen did not change after the send at 1200 baud\n{garbled}");
    }

    [CcgmsTheory]
    [MemberData(nameof(Interfaces))]
    public void Ccgms_ReceivesOneKilobyteStream(C64SerialInterface serialInterface, int modemPresses, int baudPresses, int baud, bool rtsCts)
    {
        using CcgmsRig rig = new(serialInterface);
        rig.Start(modemPresses, baudPresses, baud, rtsCts);

        // From the probe on, the program is listening, and the stream below must lose no byte from its first one.
        int probeBytes = ProbeUntilListening(rig);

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

        // The taken count does not prove the last byte was accepted: the final CR has no line after it. A marker that is not
        // in the stream proves it. Only if the program took that CR does END start a row of its own (otherwise it would
        // follow "0031 ..." on the same row).
        Assert.True(rig.Link.Send("END\r"));
        Assert.True(rig.WaitFor(() => rig.ScreenRows().Contains("END")), $"no END row after the stream\n{rig.Screen()}");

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

    /// <summary>
    /// CCGMS downloads 512 bytes with XMODEM (checksum) over the user port at 2400 baud into a blank writable D64. The
    /// file on the image must equal the bytes sent; 0x1A padding after them is allowed (CP/M style end of file).
    /// </summary>
    [CcgmsTheory]
    [InlineData('S', D64Image.FileType.Seq)]
    [InlineData('P', D64Image.FileType.Prg)]
    public void Xmodem_Download(char typeKey, D64Image.FileType type)
    {
        byte[] data = Enumerable.Range(0, 512).Select(i => (byte)(i * 73 + i / 7)).ToArray();
        var sender = new XmodemSender(data);
        string diskPath = Path.Combine(Path.GetTempPath(), $"ccgms-xmodem-{Guid.NewGuid():N}.d64");
        D64Image.CreateBlank().Save(diskPath);
        try
        {
            using CcgmsRig rig = new(C64SerialInterface.UserPort, new XmodemSenderFactory(sender));
            rig.Boot();
            rig.SetModemAndBaud(0, 0, protocolPresses: 1); // F7: PROTOCOL cycles from PUNTER to XMODEM
            rig.Session.WithDiskDrive(disk => disk.Insert(diskPath, writable: true));

            rig.Session.SendKeyByte(134); // F3: download
            Assert.True(rig.WaitForScreen("ENTER FILENAME:"), rig.Screen());
            rig.Session.TypeAscii("TEST\r");
            Assert.True(rig.WaitForScreen("SR?"), rig.Screen());
            rig.Session.SendKeyByte((byte)typeKey);

            Assert.True(rig.WaitFor(() => sender.Finished), $"sender={sender.Status}\n{rig.Screen()}");
            rig.Run(600); // the program writes the file after the final ACK

            rig.Session.WithDiskDrive(disk => disk.Eject()); // ejecting flushes the written file to the image
            D64Image image = D64Image.Open(diskPath);
            D64Image.Entry entry = Assert.Single(image.DirectoryEntries());
            Assert.Equal(type, entry.Type);
            byte[] file = image.ReadFile(entry);
            Assert.True(file.Length >= data.Length, $"file={file.Length} bytes\n{rig.Screen()}");
            Assert.Equal(data, file[..data.Length]);
            Assert.All(file[data.Length..], padding => Assert.Equal(0x1A, padding));
        }
        finally
        {
            File.Delete(diskPath);
        }
    }
}
