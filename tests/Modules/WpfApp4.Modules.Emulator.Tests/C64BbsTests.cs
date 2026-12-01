using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64BbsTests
{
    /// <summary>The KERNAL's RS-232 routines read the banner of the built-in board off the cable and answer its prompt.</summary>
    [C64RealRomFact]
    public void Kernal_ReadsTheBannerAndLogsIn()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        Assert.True(session.UsingRealRoms, "The real C64 ROMs are present in roms/c64 but the session did not load them.");
        using SerialLink link = new([new BbsPeripheralFactory()]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("bbs"));
        link.Configure(new SerialLineSettings(300), false);
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) session.StepFrame();
        }

        Run(200);
        // The caller presses RETURN (the board is silent until then), and what comes back is printed.
        session.TypeAscii("10 OPEN2,2,0,CHR$(6):PRINT#2,CHR$(13);\r20 GET#2,A$:IFA$<>\"\"THENPRINTA$;\r30 GOTO20\rRUN\r");
        Run(3_000);

        string Screen() => new([.. session.ReadMemory(0x0400, 1000)
            .Select(code => (char)(code is >= 1 and <= 26 ? 'A' + code - 1 : code is >= 32 and < 64 ? code : ' '))]);

        // The first byte may arrive shifted (see C64SerialTests), the rest is read correctly; letters of the banner that are
        // lower case in ASCII show as PETSCII graphics, so only the capitals are checked.
        Assert.Contains("BBS", Screen(), StringComparison.Ordinal);
        Assert.Contains("BBS ***", Screen(), StringComparison.Ordinal);
    }
}
