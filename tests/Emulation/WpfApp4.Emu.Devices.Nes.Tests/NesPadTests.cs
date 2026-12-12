using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NesPadTests
{
    // Bit order of Buttons: A, B, Select, Start, Up, Down, Left, Right (bit 0 = A).
    private const byte ButtonA = 1 << 0;
    private const byte ButtonB = 1 << 1;
    private const byte ButtonStart = 1 << 3;
    private const byte ButtonLeft = 1 << 6;

    [Fact]
    public void Reads_Eight_Buttons_In_Order_A_B_Select_Start_Up_Down_Left_Right()
    {
        // nesdev "Standard controller": the serial report is A, B, Select, Start, Up, Down, Left, Right.
        for (int button = 0; button < 8; button++)
        {
            var pad = new NesPad { Buttons = (byte)(1 << button) };
            pad.Strobe(true);
            pad.Strobe(false);

            for (int read = 0; read < 8; read++)
            {
                Assert.Equal(read == button, pad.ReadBit());
            }
        }
    }

    [Fact]
    public void After_Eight_Reads_Returns_One()
    {
        var pad = new NesPad { Buttons = 0 };
        pad.Strobe(true);
        pad.Strobe(false);

        for (int read = 0; read < 8; read++)
        {
            pad.ReadBit();
        }

        // Official pads return 1 after the eight button bits (nesdev "Standard controller").
        Assert.True(pad.ReadBit());
        Assert.True(pad.ReadBit());
        Assert.True(pad.ReadBit());
    }

    [Fact]
    public void While_Strobe_High_Returns_A_Repeatedly()
    {
        var pad = new NesPad { Buttons = ButtonA | ButtonB | ButtonStart };
        pad.Strobe(true);

        // While strobe is high the pad keeps reloading and answers with A only.
        for (int read = 0; read < 5; read++)
        {
            Assert.True(pad.ReadBit());
        }

        pad.Buttons = ButtonB;
        Assert.False(pad.ReadBit());
        Assert.False(pad.ReadBit());
    }

    [Fact]
    public void Reload_On_Strobe_Falling_Edge()
    {
        var pad = new NesPad { Buttons = ButtonB };
        pad.Strobe(true);
        pad.Strobe(false);

        Assert.False(pad.ReadBit()); // A
        Assert.True(pad.ReadBit());  // B

        // A new strobe pulse starts the report again from A, even after a partial read.
        pad.Strobe(true);
        pad.Strobe(false);

        Assert.False(pad.ReadBit()); // A
        Assert.True(pad.ReadBit());  // B
    }

    [Fact]
    public void Capture_And_Restore_Keep_Report_Position()
    {
        var pad = new NesPad { Buttons = ButtonLeft };
        pad.Strobe(true);
        pad.Strobe(false);
        pad.ReadBit(); // A
        pad.ReadBit(); // B
        byte[] state = pad.CaptureState();

        var restored = new NesPad();
        restored.RestoreState(state);

        for (int read = 2; read < 8; read++)
        {
            Assert.Equal(read == 6, restored.ReadBit());
        }
        Assert.Equal(ButtonLeft, restored.Buttons);
    }
}
