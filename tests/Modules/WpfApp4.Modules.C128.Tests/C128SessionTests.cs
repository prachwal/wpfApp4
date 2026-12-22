using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.C128.Services;

namespace WpfApp4.Modules.C128.Tests;

public sealed class C128SessionTests
{
    [Fact]
    public void SystemRomSetDescribesAllFilesRequiredByTheLoader()
    {
        using var session = new C128EmulatorSession(() => null);
        var files = session.SystemRomFiles("c128");
        Assert.Equal(5, files.Count);
        Assert.Contains(files, file => file.Role == "basic" && file.Paths.Contains("c128/basic.rom"));
        Assert.Contains(files, file => file.Role == "system" && file.Paths.Contains("c128/system.rom"));
        Assert.Contains(files, file => file.Role == "character" && file.Paths.Contains("c128/chargen.rom"));
        Assert.Contains(files, file => file.Role == "c64Basic" && file.Paths.Contains("c64/c64-basic.bin"));
        Assert.Contains(files, file => file.Role == "c64Kernal" && file.Paths.Contains("c64/c64-kernal.bin"));
    }

    [Fact]
    public void MissingRomsDoNotStartMachine()
    {
        using var session = new C128EmulatorSession(() => null);
        Assert.False(session.HasValidRoms);
        Assert.False(session.EnsureInitialized());
        Assert.False(session.StepFrame());
        Assert.False(session.SelectProfile("unknown"));
    }

    [Fact]
    public void SyntheticRomsSupportVideoAndStateRoundTrip()
    {
        using var session = new C128EmulatorSession(() => new(new byte[0x8000], new byte[0x4000],
            new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        Assert.True(session.EnsureInitialized());
        session.SetDisplay80(true);
        Assert.True(session.Display80);
        Assert.Equal(640, session.FrameWidth);
        byte[] state = session.SaveState();
        session.SetDisplay80(false);
        session.LoadState(state);
        Assert.True(session.Display80);
        Assert.False(session.SetJoystick(3, JoystickButtons.Fire));
        Assert.True(session.SetJoystick(2, JoystickButtons.Fire));
    }
}
