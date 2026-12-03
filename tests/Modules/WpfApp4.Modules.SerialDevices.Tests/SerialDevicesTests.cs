using WpfApp4.Emu.Abstractions;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.SerialDevices.Tests;

public sealed class SerialDevicesTests
{
    private sealed class Clock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp() => _now;

        public void Advance(int milliseconds) => _now += milliseconds;
    }

    private static void Write(ISerialPeripheral device, string text)
    {
        foreach (var value in Encoding.ASCII.GetBytes(text)) device.Receive(value);
    }

    private static string Read(ISerialPeripheral device)
    {
        StringBuilder text = new();
        while (device.TryRead(out var value)) _ = text.Append((char)value);
        return text.ToString();
    }

    private static string ReadUntil(ISerialPeripheral device, string expected)
    {
        StringBuilder text = new();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!text.ToString().Contains(expected, StringComparison.Ordinal) && DateTime.UtcNow < deadline)
        {
            _ = text.Append(Read(device));
            Thread.Sleep(10);
        }

        Assert.Contains(expected, text.ToString());
        return text.ToString();
    }

    private static ModemPeripheral QuietModem(TimeProvider clock, bool network = false, bool local = false)
    {
        ModemPeripheral modem = new(network, clock, local);
        Write(modem, "ATE0\r");
        _ = Read(modem);
        return modem;
    }

    [Fact]
    public void Loopback_ReturnsTheBytesInOrder_AndStopsAtItsLimit()
    {
        using LoopbackPeripheral loopback = new();

        Write(loopback, "ABC");
        Assert.Equal("ABC", Read(loopback));

        for (var i = 0; i < LoopbackPeripheral.Capacity + 100; i++) loopback.Receive(1);
        Assert.Equal(LoopbackPeripheral.Capacity, Read(loopback).Length);
    }

    [Fact]
    public void Terminal_SendsTypedTextAsBytes_AndRefusesWhatDoesNotFitAByte()
    {
        using TerminalPeripheral terminal = new();

        Assert.True(terminal.Send("A\n"));
        Assert.Equal("A\r", Read(terminal));
        Assert.False(terminal.Send("zażółć"));
        Assert.False(terminal.Send(new string('x', TerminalPeripheral.Capacity + 1)));
        Assert.Equal(string.Empty, Read(terminal));
    }

    [Theory]
    [InlineData("AT\r", "OK")]
    [InlineData("atz\r", "OK")]
    [InlineData("ATI\r", "WpfApp4")]
    [InlineData("ATH\r", "OK")]
    [InlineData("ATXYZ\r", "ERROR")]
    [InlineData("ATO\r", "NO CARRIER")]
    [InlineData("ATDT 555\r", "NO CARRIER")]
    public void Modem_AnswersCommands(string command, string answer)
    {
        using var modem = QuietModem(new Clock());

        Write(modem, command);

        Assert.Contains(answer, Read(modem));
    }

    [Fact]
    public void Modem_EchoesCommands_UntilAte0()
    {
        using ModemPeripheral modem = new(allowNetwork: false, new Clock());

        Write(modem, "AT\r");

        Assert.StartsWith("AT\r", Read(modem));
    }

    [Fact]
    public void Modem_DialsTheEchoService_AndReturnsToCommandsAfterPlusPlusPlusWithSilence()
    {
        Clock clock = new();
        using var modem = QuietModem(clock);
        Write(modem, "ATDT 100\r");
        Assert.Contains("CONNECT", Read(modem));

        Write(modem, "hello");
        Assert.Equal("hello", Read(modem));

        // Without the guard time the plus signs are ordinary data.
        Write(modem, "+++");
        Assert.Equal("+++", Read(modem));
        clock.Advance(2_000);
        Assert.Equal(string.Empty, Read(modem));

        clock.Advance(2_000);
        Write(modem, "+++");
        _ = Read(modem);
        clock.Advance(1_100);
        Assert.Contains("OK", Read(modem));
        Write(modem, "ATO\r");
        Assert.Contains("CONNECT", Read(modem));
        Write(modem, "x");
        Assert.Equal("x", Read(modem));
    }

    [Fact]
    public void Modem_WithoutNetwork_NeverDialsAHost()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(new Clock());

        Write(modem, $"ATDT 127.0.0.1:{port}\r");

        Assert.Contains("NO CARRIER", Read(modem));
        Thread.Sleep(100);
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task NetworkModem_TalksOverTcp_AndReportsALostCarrier()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(TimeProvider.System, network: true, local: true);
        modem.SetNetworkConsent(true);

        Write(modem, $"ATDT 127.0.0.1:{port}\r");
        using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        _ = ReadUntil(modem, "CONNECT");

        Write(modem, "ping");
        var received = new byte[4];
        await server.GetStream().ReadExactlyAsync(received).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("ping", Encoding.ASCII.GetString(received));
        await server.GetStream().WriteAsync("pong"u8.ToArray());
        _ = ReadUntil(modem, "pong");

        server.Close();
        _ = ReadUntil(modem, "NO CARRIER");
    }

    [Fact]
    public async Task NetworkModem_ReportsALostCarrier_EvenWhenTheComputerHasNotReadAnything()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(TimeProvider.System, network: true, local: true);
        modem.SetNetworkConsent(true);
        Write(modem, $"ATDT 127.0.0.1:{port}\r");
        using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        _ = ReadUntil(modem, "CONNECT 9600\r\n");

        // Exactly as much as the modem can hold, then the other side hangs up.
        await server.GetStream().WriteAsync(new byte[64 * 1024]);
        server.Close();
        Assert.True(SpinWait.SpinUntil(() => modem.Status == "AT", TimeSpan.FromSeconds(10)));

        Assert.EndsWith("NO CARRIER\r\n", Read(modem));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.5.5.5", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("::1", true)]
    [InlineData("::", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("192.168.1.10", false)]
    [InlineData("93.184.216.34", false)]
    [InlineData("2606:2800:220:1::1", false)]
    public void NetworkModem_KnowsWhichAddressesAreThisComputer(string address, bool local) =>
        Assert.Equal(local, ModemPeripheral.IsLocalTarget(IPAddress.Parse(address)));

    [Fact]
    public void NetworkPolicyBlocksResolvedHostAddressesIncludingMappedIpv4()
    {
        HashSet<IPAddress> local = [IPAddress.Parse("192.0.2.9")];
        Assert.True(HostNetworkPolicy.IsLocalTarget(IPAddress.Parse("192.0.2.9"), local));
        Assert.True(HostNetworkPolicy.IsLocalTarget(IPAddress.Parse("::ffff:192.0.2.9"), local));
        Assert.False(HostNetworkPolicy.IsLocalTarget(IPAddress.Parse("192.0.2.10"), local));
    }

    [Fact]
    public void Link_KeepsAByteTheComputerCannotTakeYet_AndRecordsWhatItSends()
    {
        using SerialLink link = new([new LoopbackPeripheralFactory(), new TerminalPeripheralFactory()]);
        Assert.False(link.Attach("nope"));
        Assert.True(link.Attach("loopback"));
        foreach (var value in "ok\r\n"u8) link.FromMachine(value);
        var taken = new List<byte>();
        var room = 1;

        link.Pump(value => room-- > 0 && Add(value));
        room = 10;
        link.Pump(value => room-- > 0 && Add(value));

        Assert.Equal("ok\r\n"u8.ToArray(), taken);
        Assert.Equal("ok\n", link.ReadTranscript());
        Assert.False(link.Send("x"), "only a device you can type into takes text");

        bool Add(byte value)
        {
            taken.Add(value);
            return true;
        }
    }

    [Fact]
    public void Link_LimitsItsTranscript_AndDetachingDropsWhatWasOnTheWire()
    {
        using SerialLink link = new([new LoopbackPeripheralFactory()]);
        _ = link.Attach("loopback");
        for (var i = 0; i < SerialLink.MaxTranscript + 500; i++) link.FromMachine((byte)'a');

        Assert.Equal(SerialLink.MaxTranscript, link.ReadTranscript().Length);
        Assert.True(link.Attach(null));
        var delivered = 0;
        link.Pump(_ => ++delivered > 0);

        Assert.Equal(0, delivered);
        Assert.Null(link.AttachedId);
        link.ClearTranscript();
        Assert.Equal(string.Empty, link.ReadTranscript());
    }

    [Fact]
    public void Module_RegistersItsDevices_AndNoScreen()
    {
        SerialDevicesModule module = new();
        ServiceCollection services = new();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        Assert.Equal(["terminal", "loopback", "bbs", "file", "modem", "modem-tcp"], provider.GetServices<ISerialPeripheralFactory>().Select(f => f.Id));
        Assert.Empty(module.GetNavigationItems());
        Assert.Empty(module.GetResourceDictionaryUris());
        foreach (var factory in provider.GetServices<ISerialPeripheralFactory>())
        {
            using var device = factory.Create();
            Assert.False(string.IsNullOrWhiteSpace(device.Status));
        }
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public void NetworkModem_DoesNotDialThisComputer_UnlessAllowed(string host)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(TimeProvider.System, network: true);
        modem.SetNetworkConsent(true);

        Write(modem, $"ATDT {host}:{port}\r");

        _ = ReadUntil(modem, "NO CARRIER");
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task NetworkModem_DoesNotDial_UntilTheUserAllowsIt()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(TimeProvider.System, network: true, local: true);
        Assert.True(modem.CanCallNetwork);
        Assert.False(modem.NetworkConsent);

        // The same ATDT the program, the panel or MCP would send.
        Write(modem, $"ATDT 127.0.0.1:{port}\r");
        _ = ReadUntil(modem, "NO CARRIER");
        Assert.True(modem.DialRefused);
        Assert.Equal("AT", modem.Status);
        Thread.Sleep(100);
        Assert.False(listener.Pending());

        modem.SetNetworkConsent(true);
        Write(modem, $"ATDT 127.0.0.1:{port}\r");
        using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        _ = ReadUntil(modem, "CONNECT");
        Assert.False(modem.DialRefused);
    }

    [Fact]
    public async Task NetworkModem_SwitchingConsentOffDuringACall_HangsUp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var modem = QuietModem(TimeProvider.System, network: true, local: true);
        modem.SetNetworkConsent(true);
        Write(modem, $"ATDT 127.0.0.1:{port}\r");
        using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        _ = ReadUntil(modem, "CONNECT");

        modem.SetNetworkConsent(false);

        // Hung up like ATH: no carrier, and nothing reported for a call the user ended.
        Assert.Equal("AT", modem.Status);
        Assert.False(modem.Lines.Dcd);
        Assert.False(modem.DialRefused);
    }

    [Fact]
    public void NetworkConsent_StartsOffForEveryPlug_AndDetachingOrRecreatingResetsIt()
    {
        using SerialLink link = new([new ModemPeripheralFactory(allowNetwork: true, allowLocalTargets: true), new ModemPeripheralFactory(allowNetwork: false)]);
        Assert.True(link.Attach("modem-tcp"));
        link.AttachedPeripheral<ISerialNetworkConsent>()!.SetNetworkConsent(true);
        Assert.True(link.AttachedPeripheral<ISerialNetworkConsent>()!.NetworkConsent);

        Assert.True(link.Attach(null));
        Assert.True(link.Attach("modem-tcp"));
        Assert.False(link.AttachedPeripheral<ISerialNetworkConsent>()!.NetworkConsent);

        link.AttachedPeripheral<ISerialNetworkConsent>()!.SetNetworkConsent(true);
        using SerialLink recreated = new([new ModemPeripheralFactory(allowNetwork: true)]);
        Assert.True(recreated.Attach("modem-tcp"));
        Assert.False(recreated.AttachedPeripheral<ISerialNetworkConsent>()!.NetworkConsent);

        Assert.True(link.Attach("modem"));
        Assert.False(link.AttachedPeripheral<ISerialNetworkConsent>()!.CanCallNetwork);
    }
}
