using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.C128.Services;

namespace WpfApp4.Modules.C128.Tests;

public sealed class C128SessionTests
{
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
