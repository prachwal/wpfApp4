using System.IO;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

/// <summary>Where the real C64 ROM set comes from. The ROMs are local, never in the repository.</summary>
internal static class C64RealRoms
{
    private static readonly string[][] Sets =
    [
        ["c64-basic.bin", "c64-kernal.bin", "chargen-901225-01.bin"],
        ["c64-basic-open.rom", "c64-kernal-open.rom", "c64-chargen-open.rom"],
    ];

    public static string? SkipReason => Sets.Any(IsComplete) ? null
        : "Real C64 ROMs required: roms/c64 (the original or the open set).";

    private static bool IsComplete(string[] files)
    {
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            if (files.All(file => File.Exists(Path.Combine(dir, "roms", "c64", file)))) return true;
        }

        return false;
    }
}

/// <summary>Skips the test when no real C64 ROM set is present; the test then asserts that the session loaded them.</summary>
public sealed class C64RealRomFactAttribute : FactAttribute
{
    public C64RealRomFactAttribute() => Skip = C64RealRoms.SkipReason;
}

public sealed class C64SerialTests
{
    /// <summary>The KERNAL's RS-232 routines (OPEN with CHR$(6), 300 baud) send and read text over a terminal on the cable.</summary>
    [C64RealRomFact]
    public void Kernal_SendsThroughTheCable_AndReadsWhatComesBack()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        Assert.True(session.UsingRealRoms, "The real C64 ROMs are present in roms/c64 but the session did not load them.");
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
    [C64RealRomFact]
    public void Kernal_At2400Baud_ReadsWhatComesBack()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        Assert.True(session.UsingRealRoms, "The real C64 ROMs are present in roms/c64 but the session did not load them.");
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
    [C64RealRomFact]
    public void Kernal_At300Baud_OverA2400Cable_DoesNotReadCleanly()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        Assert.True(session.UsingRealRoms, "The real C64 ROMs are present in roms/c64 but the session did not load them.");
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
