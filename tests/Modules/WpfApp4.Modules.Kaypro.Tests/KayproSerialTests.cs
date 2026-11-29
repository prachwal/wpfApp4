using System.Reflection;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproSerialTests
{
    /// <summary>Both directions between the cable and channel A of the Kaypro's Z80 SIO.</summary>
    [Fact]
    public void Cable_IsWiredToSioChannelA()
    {
        using KayproEmulatorSession session = new();
        if (!session.EnsureInitialized()) return;
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("terminal"));
        _ = session.StepAndPublishFrame();
        var built = (BuiltMachine)typeof(KayproEmulatorSession).GetField("_built", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
        var sio = ((KayproBus)built.Machine.Bus).Sio;

        sio.Out(2, 5);    // WR5
        sio.Out(2, 0x68); // 8 bits, transmitter enabled
        sio.Out(0, (byte)'H');
        Assert.Equal("H", link.ReadTranscript());

        sio.Out(2, 3);    // WR3
        sio.Out(2, 0xC1); // 8 bits, receiver enabled
        Assert.True(link.Send("Q"));
        _ = session.StepAndPublishFrame();

        Assert.Equal((byte)'Q', sio.In(0));
    }
}
