using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64SerialTests
{
    /// <summary>The C64's own RS-232 routines (300 baud) over the cable; skipped without the real ROMs.</summary>
    [Fact]
    public void Kernal_SendsThroughTheCable_AndReadsWhatComesBack()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        if (!session.UsingRealRoms) return;
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("terminal"));
        link.Configure(new SerialLineSettings(300), false);
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) session.StepFrame();
        }

        Run(200);
        session.TypeAscii("10 OPEN2,2,0,CHR$(6):PRINT#2,\"HI\";\r20 GET#2,A$:IFA$<>\"\"THENPRINTA$;\r30 GOTO20\rRUN\r");
        Run(1_600);
        Assert.Equal("HI", link.ReadTranscript());

        // The KERNAL listens only once GET# runs, and OPEN leaves its start-bit flag ($A9) unset, so the very first
        // byte comes in shifted, as on the real machine. Everything after it is read correctly.
        Assert.True(link.Send("?"));
        Run(200);
        Assert.True(link.Send("OK"));
        Run(500);

        string screen = new([.. session.ReadMemory(0x0400, 1000)
            .Select(code => (char)(code is >= 1 and <= 26 ? 'A' + code - 1 : code is >= 32 and < 64 ? code : ' '))]);
        Assert.True(screen.Contains("OK", StringComparison.Ordinal), screen.Replace("          ", string.Empty));
    }

    /// <summary>The KERNAL at 2400 baud (CHR$(10)) over a cable set to 2400: the bit time comes from the chip, not from RAM.</summary>
    [Fact]
    public void Kernal_At2400Baud_ReadsWhatComesBack()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        if (!session.UsingRealRoms) return;
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("terminal"));
        link.Configure(new SerialLineSettings(2400), false);
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) session.StepFrame();
        }

        Run(200);
        session.TypeAscii("10 OPEN2,2,0,CHR$(10):PRINT#2,\"HI\";\r20 GET#2,A$:IFA$<>\"\"THENPRINTA$;\r30 GOTO20\rRUN\r");
        Run(1_600);
        Assert.Equal("HI", link.ReadTranscript());

        // Receiving at 2400 baud: the same warm-up and the same first-byte caveat as the 300-baud test.
        // The KERNAL cannot receive back-to-back 2400 8N1 frames (it re-arms FLAG about 13 cycles too late), so the
        // bytes are paced here; the first test covers back-to-back bytes at 300 baud.
        string Screen() => new([.. session.ReadMemory(0x0400, 1000)
            .Select(code => (char)(code is >= 1 and <= 26 ? 'A' + code - 1 : code is >= 32 and < 64 ? code : ' '))]);

        Assert.True(link.Send("?"));
        Run(200);
        Assert.True(link.Send("O"));
        for (int i = 0; i < 600 && !Screen().TrimEnd().EndsWith('O'); i++) session.StepFrame();
        Assert.True(link.Send("K"));
        Run(500);

        string screen = Screen();
        Assert.True(screen.Contains("OK", StringComparison.Ordinal), screen.Replace("          ", string.Empty));
    }

    /// <summary>A 300-baud program over a 2400-baud cable must not read cleanly: the frames are wrong on the wire.</summary>
    [Fact]
    public void Kernal_At300Baud_OverA2400Cable_DoesNotReadCleanly()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        if (!session.UsingRealRoms) return;
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("terminal"));
        link.Configure(new SerialLineSettings(2400), false);
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) session.StepFrame();
        }

        Run(200);
        session.TypeAscii("10 OPEN2,2,0,CHR$(6):PRINT#2,\"HI\";\r20 GET#2,A$:IFA$<>\"\"THENPRINTA$;\r30 GOTO20\rRUN\r");
        Run(1_600);
        Assert.True(link.FramingErrors > 0, $"transcript=[{link.ReadTranscript()}] framing={link.FramingErrors}");
    }
}
