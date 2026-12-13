using WpfApp4.Modules.SinclairQl.Services;

namespace WpfApp4.Modules.SinclairQl.Tests;

public sealed class QlBootRomTests
{
    // The local ROM (Minerva 1.98 in the ql_js.rom slot) has to reach the SuperBASIC prompt: after its ~10 s
    // F1/F2 wait it selects the TV screen (8 colours, tv_def windows) and then echoes typed input in the
    // bottom 448x40 command window. Skipped when the optional local ROM is absent.
    [LocalQlRomFact]
    public void RomBootsToTheSuperBasicPromptAndEchoesTypedInput()
    {
        using SinclairQlEmulatorSession session = new();
        Assert.True(session.HasRom);
        uint[] frame = new uint[512 * 256];
        long version = -1;
        for (int i = 0; i < 700; i++) session.StepFrame(); // 14 s emulated, past the boot prompt timeout

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(0xFF0000FFu, frame[(16 * 512) + 32]);   // blue paper of the TV console window at (32,16)
        Assert.Equal(0, CountInk(frame, 216));               // empty command window at y_0 = 216

        Assert.True(session.TypeText("PRINT 2+2\r"));
        for (int i = 0; i < 60; i++) session.StepFrame();
        Assert.True(session.TryRender(ref version, frame));
        Assert.True(CountInk(frame, 216) > 0, "SuperBASIC must echo typed input in the command window.");
    }

    // White ink pixels below the given row: the echo of typed characters in the black command strip.
    private static int CountInk(uint[] frame, int firstRow)
    {
        int count = 0;
        for (int i = firstRow * 512; i < frame.Length; i++)
            if (frame[i] == 0xFFFFFFFFu) count++;
        return count;
    }
}
