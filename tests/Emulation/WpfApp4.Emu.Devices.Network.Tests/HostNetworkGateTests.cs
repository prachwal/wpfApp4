using System.Net;
using System.Net.Sockets;

namespace WpfApp4.Emu.Devices.Network.Tests;

/// <summary>Counts what the gate and the backends report; the tests read it instead of a log.</summary>
internal sealed class RecordingAudit : INetworkAudit
{
    public List<string> Events { get; } = [];

    public void ConsentChanged(string backend, bool granted) => Events.Add($"consent:{backend}:{granted}");

    public void ConnectionOpened(string protocol, string address, int port) => Events.Add($"open:{protocol}:{address}:{port}");

    public void Denied(DenyReason reason, string protocol, long suppressed) => Events.Add($"denied:{reason}:{protocol}:{suppressed}");

    public void Notice(string message) => Events.Add("notice:" + message);
}

public sealed class HostNetworkGateTests
{
    private static readonly IPAddress OwnAddress = IPAddress.Parse("203.0.113.9");

    private sealed class Clock
    {
        public long Now = 1_000_000;
    }

    private static (HostNetworkGate Gate, NetworkConsent Consent, RecordingAudit Audit, int[] Sockets) Make(NetworkOptions? options = null, bool consent = true, Clock? clock = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        var consentState = new NetworkConsent();
        consentState.Set(consent);
        var audit = new RecordingAudit();
        int[] sockets = [0];
        clock ??= new Clock();
        var environment = new GateEnvironment
        {
            Clock = () => clock.Now,
            LocalAddresses = () => new HashSet<IPAddress> { OwnAddress, IPAddress.Parse("192.168.1.50") },
            SocketFactory = (family, type, protocol) =>
            {
                sockets[0]++;
                return new Socket(family, type, protocol);
            },
            Resolver = resolver,
            Pinger = (_, data, _) => Task.FromResult<byte[]?>(data),
        };
        return (new HostNetworkGate(options ?? new NetworkOptions(), consentState, audit, environment), consentState, audit, sockets);
    }

    [Theory]
    [InlineData("127.0.0.1", "Local")]
    [InlineData("127.0.0.2", "Local")]
    [InlineData("127.255.255.254", "Local")]
    [InlineData("::ffff:127.0.0.1", "Local")]
    [InlineData("0.0.0.0", "Local")]
    [InlineData("0.1.2.3", "Local")]
    [InlineData("169.254.10.10", "Local")]
    [InlineData("203.0.113.9", "Local")]
    [InlineData("::ffff:203.0.113.9", "Local")]
    [InlineData("10.0.0.1", "Private")]
    [InlineData("10.255.255.255", "Private")]
    [InlineData("::ffff:10.0.0.1", "Private")]
    [InlineData("172.16.0.1", "Private")]
    [InlineData("172.31.255.255", "Private")]
    [InlineData("192.168.0.1", "Private")]
    [InlineData("100.64.0.1", "Private")]
    [InlineData("100.127.255.254", "Private")]
    [InlineData("224.0.0.1", "Special")]
    [InlineData("239.255.255.250", "Special")]
    [InlineData("240.0.0.1", "Special")]
    [InlineData("255.255.255.255", "Special")]
    [InlineData("::1", "Ipv6")]
    [InlineData("fe80::1", "Ipv6")]
    [InlineData("fc00::1", "Ipv6")]
    [InlineData("2001:db8::1", "Ipv6")]
    [InlineData("93.184.216.34", null)]
    [InlineData("8.8.8.8", null)]
    [InlineData("172.15.255.255", null)]
    [InlineData("172.32.0.1", null)]
    [InlineData("100.63.255.255", null)]
    [InlineData("100.128.0.1", null)]
    [InlineData("192.169.0.1", null)]
    [InlineData("11.0.0.1", null)]
    public void DefaultPolicy_BlocksLocalPrivateSpecialAndIpv6(string address, string? expected)
    {
        var (gate, _, _, _) = Make();
        DenyReason? verdict = gate.CheckAddress(IPAddress.Parse(address));
        verdict?.ToString().Should().Be(expected);
        (verdict is null).Should().Be(expected is null);
    }

    [Theory]
    [InlineData("127.0.0.1", true, false, null)]
    [InlineData("203.0.113.9", true, false, null)]
    [InlineData("169.254.1.1", true, false, null)]
    [InlineData("10.0.0.1", true, false, "Private")]
    [InlineData("192.168.1.50", false, true, "Local")] // the host's own private address stays a local target
    [InlineData("192.168.1.51", false, true, null)]
    [InlineData("10.0.0.1", false, true, null)]
    [InlineData("100.64.0.1", false, true, null)]
    [InlineData("127.0.0.1", false, true, "Local")]
    [InlineData("127.0.0.1", true, true, null)]
    [InlineData("10.0.0.1", true, true, null)]
    [InlineData("224.0.0.1", true, true, "Special")]
    [InlineData("255.255.255.255", true, true, "Special")]
    [InlineData("::1", true, true, "Ipv6")]
    public void TheTwoExceptions_AreSeparate_AndNeverOpenMulticast(string address, bool allowLocal, bool allowPrivate, string? expected)
    {
        var (gate, _, _, _) = Make(new NetworkOptions { AllowLocalTargets = allowLocal, AllowPrivateTargets = allowPrivate });
        gate.CheckAddress(IPAddress.Parse(address))?.ToString().Should().Be(expected);
    }

    [Fact]
    public void TheExceptions_AreAnnouncedWhenOn()
    {
        var (_, _, audit, _) = Make(new NetworkOptions { AllowLocalTargets = true, AllowPrivateTargets = true });
        audit.Events.Should().Contain(e => e.StartsWith("notice:Network:AllowLocalTargets"));
        audit.Events.Should().Contain(e => e.StartsWith("notice:Network:AllowPrivateTargets"));
    }

    [Theory]
    [InlineData(25, true)]
    [InlineData(135, true)]
    [InlineData(136, true)]
    [InlineData(137, true)]
    [InlineData(138, true)]
    [InlineData(139, true)]
    [InlineData(445, true)]
    [InlineData(3389, true)]
    [InlineData(5985, true)]
    [InlineData(5986, true)]
    [InlineData(22, false)]
    [InlineData(23, false)]
    [InlineData(80, false)]
    [InlineData(443, false)]
    [InlineData(53, false)]
    [InlineData(587, false)]
    public void BlockedPorts_AreTheOnesFromTheReview(int port, bool blocked)
    {
        var (gate, _, _, _) = Make();
        gate.IsPortBlocked(port).Should().Be(blocked);
    }

    [Fact]
    public async Task ABlockedPort_GetsNoSocket()
    {
        var (gate, _, _, sockets) = Make();
        (await gate.ConnectTcpAsync(IPAddress.Parse("93.184.216.34"), 445, CancellationToken.None)).Should().BeNull();
        gate.OpenUdp(IPAddress.Parse("93.184.216.34"), 25).Should().BeNull();
        sockets[0].Should().Be(0);
        gate.Counters.DeniedByReason[DenyReason.Port].Should().Be(2);
    }

    [Fact]
    public async Task WithoutConsent_NothingIsOpened_ResolvedOrPinged()
    {
        int resolved = 0;
        var (gate, _, _, sockets) = Make(consent: false, resolver: (_, _) =>
        {
            resolved++;
            return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });
        IPAddress target = IPAddress.Parse("93.184.216.34");

        (await gate.ConnectTcpAsync(target, 80, CancellationToken.None)).Should().BeNull();
        gate.OpenUdp(target, 53).Should().BeNull();
        (await gate.ResolveAsync("example.org", CancellationToken.None)).Should().BeEmpty();
        (await gate.PingAsync(target, [1, 2, 3], CancellationToken.None)).Should().BeNull();

        sockets[0].Should().Be(0);
        resolved.Should().Be(0);
        gate.Counters.DeniedByReason[DenyReason.NoConsent].Should().Be(4);
    }

    [Fact]
    public async Task ConsentWithdrawn_StopsNewConnections()
    {
        var (gate, consent, _, sockets) = Make(new NetworkOptions { AllowLocalTargets = true });
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using (HostTcpConnection? first = await gate.ConnectTcpAsync(IPAddress.Loopback, port, CancellationToken.None))
        {
            first.Should().NotBeNull();
        }

        consent.Set(false);
        (await gate.ConnectTcpAsync(IPAddress.Loopback, port, CancellationToken.None)).Should().BeNull();
        sockets[0].Should().Be(1);
    }

    [Fact]
    public async Task TheSixtyFifthTcpConnection_IsRefused_AndASlotComesBackWhenOneCloses()
    {
        var clock = new Clock();
        var (gate, _, _, _) = Make(new NetworkOptions { AllowLocalTargets = true, MaxNewConnectionsPerSecond = 1000 }, clock: clock);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(200);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var open = new List<HostTcpConnection>();
        try
        {
            for (int i = 0; i < 64; i++)
            {
                open.Add((await gate.ConnectTcpAsync(IPAddress.Loopback, port, CancellationToken.None))!);
            }

            open.Should().OnlyContain(c => c != null);
            gate.Counters.OpenTcp.Should().Be(64);
            (await gate.ConnectTcpAsync(IPAddress.Loopback, port, CancellationToken.None)).Should().BeNull();
            gate.Counters.DeniedByReason[DenyReason.TcpLimit].Should().Be(1);

            open[0].Dispose();
            gate.Counters.OpenTcp.Should().Be(63);
            using HostTcpConnection? again = await gate.ConnectTcpAsync(IPAddress.Loopback, port, CancellationToken.None);
            again.Should().NotBeNull();
        }
        finally
        {
            foreach (HostTcpConnection c in open)
            {
                c.Dispose();
            }
        }
    }

    [Fact]
    public void The129thUdpFlow_IsRefused()
    {
        var (gate, _, _, _) = Make(new NetworkOptions { AllowLocalTargets = true, MaxNewConnectionsPerSecond = 1000 });
        var flows = new List<HostUdpFlow>();
        try
        {
            for (int i = 0; i < 128; i++)
            {
                flows.Add(gate.OpenUdp(IPAddress.Loopback, 40000 + (i % 1000))!);
            }

            flows.Should().OnlyContain(f => f != null);
            gate.OpenUdp(IPAddress.Loopback, 9).Should().BeNull();
            gate.Counters.DeniedByReason[DenyReason.UdpLimit].Should().Be(1);
        }
        finally
        {
            foreach (HostUdpFlow f in flows)
            {
                f.Dispose();
            }
        }
    }

    [Fact]
    public void TheNinthNewConnectionInASecond_IsRefused_AndTheNextSecondIsFree()
    {
        var clock = new Clock();
        var (gate, _, _, _) = Make(new NetworkOptions { AllowLocalTargets = true }, clock: clock);
        var flows = new List<HostUdpFlow>();
        try
        {
            for (int i = 0; i < 8; i++)
            {
                flows.Add(gate.OpenUdp(IPAddress.Loopback, 5000 + i)!);
            }

            flows.Should().OnlyContain(f => f != null);
            gate.OpenUdp(IPAddress.Loopback, 5100).Should().BeNull();
            gate.Counters.DeniedByReason[DenyReason.Rate].Should().Be(1);

            clock.Now += 1000;
            HostUdpFlow? next = gate.OpenUdp(IPAddress.Loopback, 5101);
            next.Should().NotBeNull();
            next!.Dispose();
        }
        finally
        {
            foreach (HostUdpFlow f in flows)
            {
                f.Dispose();
            }
        }
    }

    [Fact]
    public void TheBandwidthBudget_Is4MbitPerSecond_AndRefillsWithTime()
    {
        var clock = new Clock();
        var (gate, _, _, _) = Make(clock: clock);

        gate.TryTakeBandwidth(500_000).Should().BeTrue(); // a full second of budget at once
        gate.TryTakeBandwidth(1).Should().BeFalse();
        clock.Now += 100; // 50 000 B come back
        gate.TryTakeBandwidth(50_000).Should().BeTrue();
        gate.TryTakeBandwidth(1).Should().BeFalse();
        clock.Now += 10_000; // the bucket never holds more than one second
        gate.TryTakeBandwidth(500_000).Should().BeTrue();
        gate.TryTakeBandwidth(1).Should().BeFalse();
    }

    [Fact]
    public async Task ANameIsResolvedOnce_AndOnlyAllowedAddressesComeBack()
    {
        int calls = 0;
        var (gate, _, _, sockets) = Make(resolver: (name, _) =>
        {
            calls++;
            return Task.FromResult(new[] { IPAddress.Parse("10.0.0.5"), IPAddress.Parse("93.184.216.34"), IPAddress.Loopback, IPAddress.Parse("93.184.216.34"), IPAddress.IPv6Loopback });
        });

        IPAddress[] answer = await gate.ResolveAsync("mixed.example", CancellationToken.None);

        answer.Should().Equal(IPAddress.Parse("93.184.216.34"));
        calls.Should().Be(1);
        sockets[0].Should().Be(0);
    }

    [Theory]
    [InlineData("127.0.0.1", "Local")]
    [InlineData("10.1.1.1", "Private")]
    [InlineData("192.168.1.1", "Private")]
    [InlineData("203.0.113.9", "Local")]
    public async Task ANameThatPointsAtALocalOrPrivateAddress_IsRefused_NoRebinding(string target, string reason)
    {
        int calls = 0;
        var (gate, _, _, sockets) = Make(resolver: (_, _) =>
        {
            calls++;
            return Task.FromResult(new[] { IPAddress.Parse(target) });
        });

        (await gate.ResolveAsync("rebind.example", CancellationToken.None)).Should().BeEmpty();
        // Even a guest that connects to the address anyway is stopped at the connection, with no second lookup.
        (await gate.ConnectTcpAsync(IPAddress.Parse(target), 80, CancellationToken.None)).Should().BeNull();

        calls.Should().Be(1);
        sockets[0].Should().Be(0);
        gate.Counters.DeniedByReason[Enum.Parse<DenyReason>(reason)].Should().Be(2);
    }

    [Fact]
    public async Task DnsQueries_AreLimitedToTenPerSecond()
    {
        var (gate, _, _, _) = Make(resolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));
        for (int i = 0; i < 10; i++)
        {
            (await gate.ResolveAsync("a.example", CancellationToken.None)).Should().HaveCount(1);
        }

        (await gate.ResolveAsync("a.example", CancellationToken.None)).Should().BeEmpty();
        gate.Counters.DeniedByReason[DenyReason.Dns].Should().Be(1);
    }

    [Fact]
    public async Task Ping_IsLimitedToOnePerSecond_AndFollowsTheAddressPolicy()
    {
        var clock = new Clock();
        var (gate, _, _, _) = Make(clock: clock);
        IPAddress target = IPAddress.Parse("93.184.216.34");

        (await gate.PingAsync(target, [1], CancellationToken.None)).Should().NotBeNull();
        (await gate.PingAsync(target, [1], CancellationToken.None)).Should().BeNull();
        gate.Counters.DeniedByReason[DenyReason.Icmp].Should().Be(1);
        clock.Now += 1000;
        (await gate.PingAsync(IPAddress.Loopback, [1], CancellationToken.None)).Should().BeNull();
        gate.Counters.DeniedByReason[DenyReason.Local].Should().Be(1);
        (await gate.PingAsync(target, new byte[2000], CancellationToken.None)).Should().BeNull();
        gate.Counters.DeniedByReason[DenyReason.Malformed].Should().Be(1);
    }

    [Fact]
    public void RefusalsAreLoggedOncePerReasonEveryTenSeconds_WithTheNumberOfTheOthers()
    {
        var clock = new Clock();
        var (gate, _, audit, _) = Make(clock: clock);
        for (int i = 0; i < 5; i++)
        {
            gate.NoteDenied(DenyReason.Port, "tcp");
        }

        audit.Events.Where(e => e.StartsWith("denied:Port", StringComparison.Ordinal)).Should().Equal("denied:Port:tcp:0");
        clock.Now += 10_000;
        gate.NoteDenied(DenyReason.Port, "tcp");
        audit.Events.Where(e => e.StartsWith("denied:Port", StringComparison.Ordinal)).Should().Equal("denied:Port:tcp:0", "denied:Port:tcp:4");
    }

    [Fact]
    public void ANewConnection_IsLogged_WithTheAddressAfterResolution()
    {
        var (gate, _, audit, _) = Make(new NetworkOptions { AllowLocalTargets = true });
        using HostUdpFlow? flow = gate.OpenUdp(IPAddress.Loopback, 5353);
        flow.Should().NotBeNull();
        audit.Events.Should().Contain("open:udp:127.0.0.1:5353");
    }
}
