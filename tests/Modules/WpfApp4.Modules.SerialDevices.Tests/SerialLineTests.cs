using System.Text;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.SerialDevices.Tests;

/// <summary>Line-aware cable: settings, control lines and the port adapter as the cable drives it.</summary>
public sealed class SerialLineTests
{
    /// <summary>A machine port that records what the cable hands it and can refuse bytes.</summary>
    private sealed class FakePort : ISerialMachinePort
    {
        // Starts at a value no test expects, so "never set" is visible.
        public SerialDeviceLines? DeviceLines { get; private set; } = new(true, true, true, true);

        public int DiscardCount { get; private set; }

        public List<byte> Sent { get; } = [];

        /// <summary>Bytes the port accepts before it refuses; the computer has no room.</summary>
        public int Limit { get; set; } = int.MaxValue;

        public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;

        public bool HonorRts { get; set; }

        /// <summary>Opt-in, as the 6551 and the user port do: with HonorRts and RTS low, a byte waits in the link.</summary>
        public bool HoldWhileRtsLow { get; set; }

        public bool WirePlug { get; set; }

        public SerialControlLines ComputerLines { get; set; } = new(true, false);

        public event Action<SerialByte>? FarReceived;

        public bool TrySendToComputer(byte value)
        {
            if (Sent.Count >= Limit || (HoldWhileRtsLow && HonorRts && !ComputerLines.Rts)) return false;
            Sent.Add(value);
            return true;
        }

        public void DiscardPending() => DiscardCount++;

        public void SetDeviceLines(SerialDeviceLines? lines) => DeviceLines = lines;

        public void SendFromFarEnd(SerialByte value) => FarReceived?.Invoke(value);
    }

    private static ModemPeripheral QuietModem(TimeProvider clock)
    {
        ModemPeripheral modem = new(allowNetwork: false, clock);
        foreach (var value in "ATE0\r"u8) modem.Receive(value);
        _ = modem.TryRead(out _);
        return modem;
    }

    [Fact]
    public void Defaults_Are2400_8N1_WithoutFlow()
    {
        using SerialLink link = new([]);

        Assert.Equal(SerialLineSettings.Default, link.Settings);
        Assert.False(link.RtsCtsFlow);
    }

    [Fact]
    public void Serve_CopiesSettingsFlowAndLines()
    {
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        link.Configure(new SerialLineSettings(9600, 7, SerialParity.Even), true);
        Assert.True(link.Attach("terminal"));
        SerialSocket socket = new() { Link = link };
        FakePort port = new();

        socket.Serve(port);

        Assert.Equal(new SerialLineSettings(9600, 7, SerialParity.Even), port.FarSettings);
        Assert.True(port.HonorRts);
        Assert.Equal(new SerialDeviceLines(true, true, true, false), port.DeviceLines);
        Assert.True(link.UsesLineSettings);

        port.SendFromFarEnd(new SerialByte((byte)'B', false, false));
        Assert.Equal("B", link.ReadTranscript());
    }

    [Fact]
    public void HonorRts_QueueHoldsTheBytesUntilTheComputerRaisesRts()
    {
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        link.Configure(new SerialLineSettings(9600), rtsCtsFlow: true);
        Assert.True(link.Attach("terminal"));
        SerialSocket socket = new() { Link = link };
        FakePort port = new() { HoldWhileRtsLow = true, ComputerLines = new SerialControlLines(Dtr: true, Rts: false) };

        Assert.True(link.Send("AB"));
        socket.Serve(port);
        socket.Serve(port);
        Assert.Empty(port.Sent);

        port.ComputerLines = new SerialControlLines(Dtr: true, Rts: true);
        socket.Serve(port);
        Assert.Equal("AB", Encoding.ASCII.GetString(port.Sent.ToArray()));
    }

    [Fact]
    public void Serve_ReportsNullLines_WithoutADevice()
    {
        using SerialLink link = new([]);
        SerialSocket socket = new() { Link = link };
        FakePort port = new();

        socket.Serve(port);

        Assert.Null(port.DeviceLines);
        Assert.Equal(new SerialLineSnapshot(true, false, false, false, false, false), link.Lines);
    }

    [Fact]
    public void ErrorsAreCounted()
    {
        using SerialLink link = new([new TerminalPeripheralFactory()]);

        link.FromMachine(new SerialByte(65, true, true));

        Assert.Equal(1, link.FramingErrors);
        Assert.Equal(1, link.ParityErrors);
        Assert.Equal("A", link.ReadTranscript());
    }

    [Fact]
    public void LoopbackPlug_SetsWirePlug_AndWiresControlLines()
    {
        using SerialLink link = new([new LoopbackPeripheralFactory()]);
        Assert.True(link.Attach("loopback"));
        SerialSocket socket = new() { Link = link };
        FakePort port = new() { ComputerLines = new(Dtr: true, Rts: false) };

        socket.Serve(port);

        Assert.True(port.WirePlug);
        Assert.Equal(new SerialDeviceLines(false, true, true, false), port.DeviceLines);

        // The plug is only wire: the byte is shown, but nothing is offered back to the computer.
        link.FromMachine(new SerialByte(65, false, false));
        socket.Serve(port);
        Assert.Empty(port.Sent);
    }

    [Fact]
    public void Modem_RaisesDcdOnlyDuringACall_AndDroppingDtrHangsUp()
    {
        using ModemPeripheral modem = QuietModem(TimeProvider.System);
        Assert.False(modem.Lines.Dcd);

        foreach (var value in "ATDT 100\r"u8) modem.Receive(value);
        Assert.True(modem.Lines.Dcd);

        modem.OnComputerLines(new(Dtr: true, Rts: true));
        modem.OnComputerLines(new(Dtr: false, Rts: true));

        Assert.False(modem.Lines.Dcd);
        Assert.Equal("AT", modem.Status);
    }

    [Fact]
    public void ChangingTheDevice_DiscardsPendingBytes()
    {
        using SerialLink link = new([new TerminalPeripheralFactory(), new LoopbackPeripheralFactory()]);
        SerialSocket socket = new() { Link = link };
        FakePort port = new();

        _ = link.Attach("terminal");
        socket.Serve(port);
        Assert.Equal(1, port.DiscardCount);

        socket.Serve(port);
        Assert.Equal(1, port.DiscardCount);

        _ = link.Attach("loopback");
        socket.Serve(port);
        Assert.Equal(2, port.DiscardCount);
    }

    [Fact]
    public void HoldingRtsLow_NeverGrowsWithoutBound_AndLosesNothing()
    {
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        _ = link.Attach("terminal");
        link.Configure(SerialLineSettings.Default, true);
        var text = new string(Enumerable.Range(0, 300).Select(i => (char)('A' + (i % 26))).ToArray());
        Assert.True(link.Send(text));
        SerialSocket socket = new() { Link = link };
        FakePort port = new() { Limit = 256 };

        // The computer takes 256 bytes and no more; the rest waits in the device.
        for (var i = 0; i < 10; i++) socket.Serve(port);
        Assert.Equal(256, port.Sent.Count);
        Assert.True(port.HonorRts);

        port.Limit = int.MaxValue;
        for (var i = 0; i < 10; i++) socket.Serve(port);
        Assert.Equal(Encoding.ASCII.GetBytes(text), port.Sent.ToArray());
    }

    [Fact]
    public void Configure_RejectsWhatTheCableCannotCarry()
    {
        using SerialLink link = new([]);

        Assert.Throws<ArgumentException>(() => link.Configure(new SerialLineSettings(0), false));
        Assert.Equal(SerialLineSettings.Default, link.Settings);
    }

    [Fact]
    public void ReattachingTheSameDevice_BetweenTwoServes_DiscardsWhatWasPending()
    {
        using SerialLink link = new([new TerminalPeripheralFactory()]);
        Assert.True(link.Attach("terminal"));
        SerialSocket socket = new() { Link = link };
        FakePort port = new();
        socket.Serve(port);
        var before = port.DiscardCount;

        Assert.True(link.Attach(null));
        Assert.True(link.Attach("terminal"));
        socket.Serve(port);

        Assert.Equal(before + 1, port.DiscardCount);
    }

    [Fact]
    public void SwitchingTheLink_MovesTheFarEndBytesToTheNewCable()
    {
        // Guard for the route change: no red run, the behaviour already held.
        using SerialLink first = new([new TerminalPeripheralFactory()]);
        using SerialLink second = new([new TerminalPeripheralFactory()]);
        Assert.True(first.Attach("terminal"));
        Assert.True(second.Attach("terminal"));
        SerialSocket socket = new() { Link = first };
        FakePort port = new();
        socket.Serve(port);
        port.SendFromFarEnd(new SerialByte((byte)'A', false, false));

        socket.Link = second;
        socket.Serve(port);
        port.SendFromFarEnd(new SerialByte((byte)'B', false, false));

        Assert.Contains("A", first.ReadTranscript(), StringComparison.Ordinal);
        Assert.DoesNotContain("B", first.ReadTranscript(), StringComparison.Ordinal);
        Assert.Contains("B", second.ReadTranscript(), StringComparison.Ordinal);
    }

    [Fact]
    public void Modem_ConnectsAtTheSpeedOfTheCable()
    {
        using SerialLink link = new([new ModemPeripheralFactory(allowNetwork: false)]);
        Assert.True(link.Attach(link.Factories[0].Id));
        link.Configure(new SerialLineSettings(19_200), false);
        foreach (var value in "ATE0\rATDT100\r"u8) link.FromMachine(value);
        List<byte> answer = [];

        link.Pump(value => { answer.Add(value); return true; });

        Assert.Contains("CONNECT 19200\r\n", Encoding.ASCII.GetString([.. answer]), StringComparison.Ordinal);
    }
}
