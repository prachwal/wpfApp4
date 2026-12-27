using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaParallelPortTests
{
    [Fact]
    public void FourPlayerAdapterEncodesActiveLowDirectionsAndFireLines()
    {
        AmigaParallelPort port = new() { Device = AmigaParallelDevice.FourPlayerAdapter };
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);

        // Player 3: up + right + fire -> PRB bits 0,3 low; status bit 2 (/SEL) low.
        port.SetFourPlayerJoystick(3, up: true, down: false, left: false, right: true, fire: true);
        Assert.Equal(0xF6, port.DataLines);
        Assert.Equal(0xFB, port.StatusLines);

        // Player 4: down + left + fire -> PRB bits 5,6 low; status bit 1 (/POUT) low.
        port.SetFourPlayerJoystick(4, up: false, down: true, left: true, right: false, fire: true);
        Assert.Equal(0x96, port.DataLines);
        Assert.Equal(0xF9, port.StatusLines);

        // Releasing resets active-low lines back high.
        port.Reset();
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);
    }

    [Fact]
    public void DisablingAdapterIgnoresJoystickInputAndReleasesLines()
    {
        AmigaParallelPort port = new();
        port.SetFourPlayerJoystick(3, true, false, false, false, true);
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);

        Assert.Throws<ArgumentOutOfRangeException>(() => port.SetFourPlayerJoystick(1, false, false, false, false, false));
    }
}
