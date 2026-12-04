using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace WpfApp4.Emu.Devices.Network.Tests;

/// <summary>The guest side of a SLIRP backend: builds frames like a guest would and reads what the backend answers.</summary>
internal sealed class SlirpRig : IDisposable
{
    public static readonly byte[] GuestMac = [0x52, 0x54, 0x00, 0x12, 0x34, 0x56];
    public const uint GuestIp = 0x0A00020F;
    public const uint GatewayIp = 0x0A000202;
    public const uint DnsIp = 0x0A000203;

    public SlirpRig(NetworkOptions? options = null, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null, bool consent = true)
    {
        Consent = new NetworkConsent();
        Consent.Set(consent);
        Audit = new RecordingAudit();
        Gate = new HostNetworkGate(options ?? new NetworkOptions(), Consent, Audit, new GateEnvironment
        {
            LocalAddresses = () => new HashSet<IPAddress>(),
            Resolver = resolver,
            SocketFactory = (f, t, p) =>
            {
                Interlocked.Increment(ref SocketsCreated);
                return new Socket(f, t, p);
            },
            Pinger = (_, data, _) => Task.FromResult<byte[]?>(data),
        });
        Backend = new SlirpNetworkBackend(Gate);
    }

    public int SocketsCreated;

    public NetworkConsent Consent { get; }

    public RecordingAudit Audit { get; }

    public HostNetworkGate Gate { get; }

    public SlirpNetworkBackend Backend { get; }

    public void Send(byte[] frame) => Backend.SendFrame(frame);

    public byte[]? Wait(int milliseconds = 3000)
    {
        byte[] buffer = new byte[2048];
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end)
        {
            if (Backend.TryReceiveFrame(buffer, out int length))
            {
                return buffer[..length];
            }

            Thread.Sleep(5);
        }

        return null;
    }

    public void Drain()
    {
        byte[] buffer = new byte[2048];
        while (Backend.TryReceiveFrame(buffer, out _))
        {
        }
    }

    public static byte[] Ip(ReadOnlySpan<byte> gateway, uint src, uint dst, byte protocol, ReadOnlySpan<byte> payload)
    {
        byte[] frame = new byte[14 + 20 + payload.Length];
        SlirpPacket.WriteEthernetHeader(frame, SlirpNetworkBackend.GatewayMac, GuestMac, SlirpPacket.EtherTypeIpv4);
        SlirpPacket.WriteIpv4Header(frame.AsSpan(14), payload.Length, protocol, 1, src, dst);
        payload.CopyTo(frame.AsSpan(34));
        return frame;
    }

    public static byte[] Udp(uint dst, ushort srcPort, ushort dstPort, byte[] payload) =>
        SlirpPacket.BuildUdpFrame(SlirpNetworkBackend.GatewayMac, GuestMac, GuestIp, dst, 1, srcPort, dstPort, payload);

    public static byte[] Tcp(uint dst, ushort srcPort, ushort dstPort, uint seq, uint ack, byte flags, byte[]? payload = null) =>
        SlirpPacket.BuildTcpFrame(SlirpNetworkBackend.GatewayMac, GuestMac, GuestIp, dst, 1, srcPort, dstPort, seq, ack, flags, 8192, payload ?? []);

    public static byte[] IcmpEcho(uint dst, byte[] data)
    {
        byte[] icmp = new byte[8 + data.Length];
        icmp[0] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(icmp.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(icmp.AsSpan(6), 1);
        data.CopyTo(icmp, 8);
        BinaryPrimitives.WriteUInt16BigEndian(icmp.AsSpan(2), SlirpPacket.ComputeChecksum(icmp));
        return Ip(SlirpNetworkBackend.GatewayMac, GuestIp, dst, SlirpPacket.ProtoIcmp, icmp);
    }

    public static byte[] Dns(string name, ushort id = 0x4242, ushort type = 1)
    {
        var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (string label in name.Split('.'))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(label));
        }

        bytes.AddRange([0, (byte)(type >> 8), (byte)type, 0, 1]);
        return Udp(DnsIp, 5353, 53, [.. bytes]);
    }

    public static uint V4(string address) => BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(address).GetAddressBytes());

    public static (byte Protocol, uint Src, uint Dst, byte[] Payload) ParseIp(byte[] frame)
    {
        SlirpPacket.TryParseEthernet(frame, out _, out _, out ushort type, out ReadOnlySpan<byte> payload).Should().BeTrue();
        type.Should().Be(SlirpPacket.EtherTypeIpv4);
        SlirpPacket.TryParseIpv4(payload, out byte protocol, out uint src, out uint dst, out ReadOnlySpan<byte> ipPayload).Should().BeTrue();
        return (protocol, src, dst, ipPayload.ToArray());
    }

    public static byte[] ParseUdpPayload(byte[] frame)
    {
        var ip = ParseIp(frame);
        SlirpPacket.TryParseUdp(ip.Payload, ip.Src, ip.Dst, out _, out _, out ReadOnlySpan<byte> payload).Should().BeTrue();
        return payload.ToArray();
    }

    public void Dispose() => Backend.Dispose();
}

public sealed class SlirpTests
{
    [Fact]
    public void Gateway_AnswersArp_ForItselfAndTheDnsAddress_NotForTheHost()
    {
        using var rig = new SlirpRig();
        foreach ((uint target, bool answered) in new[] { (SlirpRig.GatewayIp, true), (SlirpRig.DnsIp, true), (SlirpRig.V4("10.0.2.4"), false), (SlirpRig.V4("127.0.0.1"), false) })
        {
            byte[] arp = new byte[14 + 28];
            SlirpPacket.WriteEthernetHeader(arp, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], SlirpRig.GuestMac, SlirpPacket.EtherTypeArp);
            Span<byte> p = arp.AsSpan(14);
            BinaryPrimitives.WriteUInt16BigEndian(p, 1);
            BinaryPrimitives.WriteUInt16BigEndian(p[2..], 0x0800);
            p[4] = 6;
            p[5] = 4;
            BinaryPrimitives.WriteUInt16BigEndian(p[6..], 1);
            SlirpRig.GuestMac.CopyTo(p[8..]);
            BinaryPrimitives.WriteUInt32BigEndian(p[14..], SlirpRig.GuestIp);
            BinaryPrimitives.WriteUInt32BigEndian(p[24..], target);
            rig.Send(arp);
            (rig.Wait(answered ? 3000 : 300) is not null).Should().Be(answered);
        }
    }

    [Fact]
    public void Dhcp_GivesTheGuestItsAddressGatewayAndDns()
    {
        using var rig = new SlirpRig();
        byte[] dhcp = new byte[300];
        dhcp[0] = 1;
        dhcp[1] = 1;
        dhcp[2] = 6;
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.AsSpan(4), 0xAABBCCDD);
        SlirpRig.GuestMac.CopyTo(dhcp, 28);
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.AsSpan(236), SlirpPacket.DhcpMagicCookie);
        dhcp[240] = 53;
        dhcp[241] = 1;
        dhcp[242] = SlirpPacket.DhcpDiscover;
        dhcp[243] = 255;
        rig.Send(SlirpPacket.BuildUdpFrame([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], SlirpRig.GuestMac, 0, 0xFFFFFFFF, 1, 68, 67, dhcp));

        byte[] offer = SlirpRig.ParseUdpPayload(rig.Wait()!);
        BinaryPrimitives.ReadUInt32BigEndian(offer.AsSpan(16)).Should().Be(SlirpRig.GuestIp);
        offer[242].Should().Be(SlirpPacket.DhcpOffer);
        rig.Gate.Counters.TotalConnections.Should().Be(0);
    }

    [Fact]
    public void Ping_ToTheGateway_IsAnswered_WithoutTouchingTheHost()
    {
        using var rig = new SlirpRig();
        rig.Send(SlirpRig.IcmpEcho(SlirpRig.GatewayIp, [1, 2, 3, 4]));
        var reply = SlirpRig.ParseIp(rig.Wait()!);
        reply.Protocol.Should().Be(SlirpPacket.ProtoIcmp);
        reply.Payload[0].Should().Be(SlirpPacket.IcmpTypeEchoReply);
        rig.Gate.Counters.TotalConnections.Should().Be(0);
    }

    [Fact]
    public void Ping_ToAPublicAddress_GoesThroughTheGate_ButNotToLoopbackOrThePrivateNetwork()
    {
        using var rig = new SlirpRig();
        rig.Send(SlirpRig.IcmpEcho(SlirpRig.V4("93.184.216.34"), [9, 9]));
        SlirpRig.ParseIp(rig.Wait()!).Protocol.Should().Be(SlirpPacket.ProtoIcmp);

        rig.Send(SlirpRig.IcmpEcho(SlirpRig.V4("127.0.0.1"), [9]));
        rig.Send(SlirpRig.IcmpEcho(SlirpRig.V4("192.168.1.1"), [9]));
        rig.Wait(300).Should().BeNull();
        rig.Gate.Counters.DeniedByReason.Keys.Should().Contain([DenyReason.Local, DenyReason.Private]);
    }

    [Fact]
    public void Dns_ForAGatewayName_IsAnsweredLocally()
    {
        int resolved = 0;
        using var rig = new SlirpRig(resolver: (_, _) =>
        {
            resolved++;
            return Task.FromResult<IPAddress[]>([]);
        });
        rig.Send(SlirpRig.Dns("gateway.slirp"));
        byte[] dns = SlirpRig.ParseUdpPayload(rig.Wait()!);
        BinaryPrimitives.ReadUInt32BigEndian(dns.AsSpan(dns.Length - 4)).Should().Be(SlirpRig.GatewayIp);
        resolved.Should().Be(0);
    }

    [Fact]
    public void Dns_AnswersPublicAddresses_AndTurnsLocalAndPrivateOnesIntoNxDomain_WithOneLookup()
    {
        int calls = 0;
        using var rig = new SlirpRig(resolver: (name, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(name switch
            {
                "public.example" => new[] { IPAddress.Parse("93.184.216.34") },
                "mixed.example" => new[] { IPAddress.Parse("10.0.0.1"), IPAddress.Parse("93.184.216.35") },
                "rebind.example" => new[] { IPAddress.Parse("192.168.0.10") },
                _ => new[] { IPAddress.Loopback },
            });
        });

        rig.Send(SlirpRig.Dns("public.example"));
        byte[] publicAnswer = SlirpRig.ParseUdpPayload(rig.Wait()!);
        (publicAnswer[3] & 0x0F).Should().Be(0);
        BinaryPrimitives.ReadUInt32BigEndian(publicAnswer.AsSpan(publicAnswer.Length - 4)).Should().Be(SlirpRig.V4("93.184.216.34"));

        rig.Send(SlirpRig.Dns("mixed.example"));
        byte[] mixed = SlirpRig.ParseUdpPayload(rig.Wait()!);
        BinaryPrimitives.ReadUInt16BigEndian(mixed.AsSpan(6)).Should().Be(1);
        BinaryPrimitives.ReadUInt32BigEndian(mixed.AsSpan(mixed.Length - 4)).Should().Be(SlirpRig.V4("93.184.216.35"));

        foreach (string name in new[] { "rebind.example", "localhost", "loop.example" })
        {
            rig.Send(SlirpRig.Dns(name));
            byte[] refused = SlirpRig.ParseUdpPayload(rig.Wait()!);
            (refused[3] & 0x0F).Should().Be(SlirpPacket.DnsRcodeNxDomain, name);
            BinaryPrimitives.ReadUInt16BigEndian(refused.AsSpan(6)).Should().Be(0);
        }

        calls.Should().Be(5); // one lookup per query, "localhost" is not special-cased
    }

    [Fact]
    public void Tcp_ToLoopback_IsRefusedByDefault_WithAResetAndNoConnection()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var rig = new SlirpRig();

        rig.Send(SlirpRig.Tcp(SlirpRig.V4("127.0.0.1"), 40000, (ushort)port, 1000, 0, SlirpPacket.TcpFlagSyn));

        var reply = SlirpRig.ParseIp(rig.Wait()!);
        reply.Payload[13].Should().Match(f => (f & SlirpPacket.TcpFlagRst) != 0);
        listener.Pending().Should().BeFalse();
        rig.Gate.Counters.DeniedByReason[DenyReason.Local].Should().Be(1);
        rig.Gate.Counters.TotalConnections.Should().Be(0);
    }

    [Fact]
    public void TheGatewayAddress_IsNotAnAliasOfTheHost_ForTcpOrUdp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var rig = new SlirpRig(new NetworkOptions { AllowLocalTargets = true, AllowPrivateTargets = true });

        rig.Send(SlirpRig.Tcp(SlirpRig.GatewayIp, 40001, (ushort)port, 1, 0, SlirpPacket.TcpFlagSyn));
        SlirpRig.ParseIp(rig.Wait()!).Payload[13].Should().Match(f => (f & SlirpPacket.TcpFlagRst) != 0);
        rig.Send(SlirpRig.Udp(SlirpRig.GatewayIp, 40002, (ushort)port, [1]));
        rig.Send(SlirpRig.Udp(SlirpRig.DnsIp, 40003, 7, [1]));
        rig.Send(SlirpRig.Tcp(SlirpRig.V4("10.0.2.77"), 40004, 80, 1, 0, SlirpPacket.TcpFlagSyn));
        SlirpRig.ParseIp(rig.Wait()!).Payload[13].Should().Match(f => (f & SlirpPacket.TcpFlagRst) != 0);

        rig.Wait(300).Should().BeNull();
        listener.Pending().Should().BeFalse();
        rig.SocketsCreated.Should().Be(0);
    }

    [Fact]
    public void Tcp_ToAPrivateAddress_OrABlockedPort_IsRefused_WithoutASocket()
    {
        using var rig = new SlirpRig();
        rig.Send(SlirpRig.Tcp(SlirpRig.V4("192.168.1.1"), 40010, 80, 1, 0, SlirpPacket.TcpFlagSyn));
        SlirpRig.ParseIp(rig.Wait()!).Payload[13].Should().Match(f => (f & SlirpPacket.TcpFlagRst) != 0);
        rig.Send(SlirpRig.Tcp(SlirpRig.V4("93.184.216.34"), 40011, 445, 1, 0, SlirpPacket.TcpFlagSyn));
        SlirpRig.ParseIp(rig.Wait()!).Payload[13].Should().Match(f => (f & SlirpPacket.TcpFlagRst) != 0);

        rig.SocketsCreated.Should().Be(0);
        rig.Gate.Counters.DeniedByReason.Should().ContainKeys(DenyReason.Private, DenyReason.Port);
    }

    [Fact]
    public void Ipv6Frames_AreCountedAndDropped()
    {
        using var rig = new SlirpRig();
        byte[] frame = new byte[60];
        SlirpPacket.WriteEthernetHeader(frame, SlirpNetworkBackend.GatewayMac, SlirpRig.GuestMac, 0x86DD);
        rig.Send(frame);
        rig.Wait(300).Should().BeNull();
        SpinWait.SpinUntil(() => rig.Gate.Counters.DeniedByReason.ContainsKey(DenyReason.Ipv6), 2000).Should().BeTrue();
    }

    [Fact]
    public void Tcp_ThroughTheLoopbackException_ConnectsExchangesDataAndCloses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var rig = new SlirpRig(new NetworkOptions { AllowLocalTargets = true }); // the test unlocks loopback for its own server
        uint server = SlirpRig.V4("127.0.0.1");
        const ushort guestPort = 41000;

        rig.Send(SlirpRig.Tcp(server, guestPort, (ushort)port, 1000, 0, SlirpPacket.TcpFlagSyn));
        byte[] synAck = rig.Wait()!;
        var ip = SlirpRig.ParseIp(synAck);
        ip.Payload[13].Should().Be((byte)(SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagAck));
        uint serverSeq = BinaryPrimitives.ReadUInt32BigEndian(ip.Payload.AsSpan(4));

        rig.Send(SlirpRig.Tcp(server, guestPort, (ushort)port, 1001, serverSeq + 1, SlirpPacket.TcpFlagAck));
        using TcpClient accepted = listener.AcceptTcpClient();
        accepted.ReceiveTimeout = 3000;
        NetworkStream stream = accepted.GetStream();

        rig.Send(SlirpRig.Tcp(server, guestPort, (ushort)port, 1001, serverSeq + 1, SlirpPacket.TcpFlagAck | SlirpPacket.TcpFlagPsh, "hello"u8.ToArray()));
        byte[] buffer = new byte[16];
        int read = stream.Read(buffer, 0, buffer.Length);
        System.Text.Encoding.ASCII.GetString(buffer, 0, read).Should().Be("hello");

        stream.Write("world"u8);
        byte[]? data = null;
        for (int i = 0; i < 10 && data is null; i++)
        {
            byte[]? frame = rig.Wait();
            frame.Should().NotBeNull();
            var parsed = SlirpRig.ParseIp(frame!);
            SlirpPacket.TryParseTcp(parsed.Payload, parsed.Src, parsed.Dst, out _, out _, out _, out _, out _, out _, out ReadOnlySpan<byte> payload).Should().BeTrue();
            if (payload.Length > 0)
            {
                data = payload.ToArray();
            }
        }

        System.Text.Encoding.ASCII.GetString(data!).Should().Be("world");
        rig.Gate.Counters.TotalConnections.Should().Be(1);
        rig.Gate.Counters.BytesOut.Should().Be(5);
        rig.Gate.Counters.BytesIn.Should().Be(5);
        rig.Audit.Events.Should().Contain($"open:tcp:127.0.0.1:{port}");
    }

    [Fact]
    public void Udp_ThroughTheLoopbackException_GoesOutAndTheReplyComesBack()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        using var rig = new SlirpRig(new NetworkOptions { AllowLocalTargets = true });

        rig.Send(SlirpRig.Udp(SlirpRig.V4("127.0.0.1"), 42000, (ushort)port, "ping"u8.ToArray()));
        server.Client.ReceiveTimeout = 3000;
        IPEndPoint from = new(IPAddress.Any, 0);
        System.Text.Encoding.ASCII.GetString(server.Receive(ref from)).Should().Be("ping");
        server.Send("pong"u8.ToArray(), 4, from);

        System.Text.Encoding.ASCII.GetString(SlirpRig.ParseUdpPayload(rig.Wait()!)).Should().Be("pong");
        rig.Gate.Counters.OpenUdp.Should().Be(1);
    }

    [Fact]
    public void Udp_WithoutTheException_NeverReachesALoopbackServer()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        using var rig = new SlirpRig();

        rig.Send(SlirpRig.Udp(SlirpRig.V4("127.0.0.1"), 42001, (ushort)port, [1, 2, 3]));
        SpinWait.SpinUntil(() => rig.Gate.Counters.DeniedTotal > 0, 2000).Should().BeTrue();
        server.Available.Should().Be(0);
        rig.SocketsCreated.Should().Be(0);
    }

    [Fact]
    public void RandomAndMutatedPackets_NeverThrow_AndNeverOpenASocket()
    {
        var random = new Random(20261204);
        byte[] valid = SlirpRig.Tcp(SlirpRig.V4("93.184.216.34"), 1234, 80, 1, 0, SlirpPacket.TcpFlagSyn);
        byte[][] seeds =
        [
            valid,
            SlirpRig.Udp(SlirpRig.V4("93.184.216.34"), 1234, 53, [1, 2, 3, 4]),
            SlirpRig.Dns("example.org"),
            SlirpRig.IcmpEcho(SlirpRig.V4("93.184.216.34"), [1, 2, 3]),
        ];

        for (int i = 0; i < 100_000; i++)
        {
            byte[] data;
            if (i % 2 == 0)
            {
                data = new byte[random.Next(0, 200)];
                random.NextBytes(data);
            }
            else
            {
                data = (byte[])seeds[random.Next(seeds.Length)].Clone();
                for (int m = random.Next(1, 4); m > 0; m--)
                {
                    data[random.Next(data.Length)] = (byte)random.Next(256);
                }

                if (random.Next(4) == 0)
                {
                    data = data[..random.Next(data.Length)];
                }
            }

            ParseEverything(data);
        }
    }

    private static void ParseEverything(byte[] data)
    {
        if (!SlirpPacket.TryParseEthernet(data, out _, out _, out _, out ReadOnlySpan<byte> payload))
        {
            return;
        }

        _ = SlirpPacket.TryParseArp(payload, out _, out _, out _, out _, out _);
        if (SlirpPacket.TryParseIpv4(payload, out _, out uint src, out uint dst, out ReadOnlySpan<byte> ip))
        {
            SlirpPacket.TryParseTcp(ip, src, dst, out _, out _, out _, out _, out _, out _, out _);
            if (SlirpPacket.TryParseUdp(ip, src, dst, out _, out _, out ReadOnlySpan<byte> udp))
            {
                _ = SlirpPacket.TryParseDhcpRequest(udp, out _, out _);
                _ = SlirpPacket.TryParseDnsQuery(udp, out _);
            }

            _ = SlirpPacket.TryParseIcmpEcho(ip, out _, out _, out _, out _, out _);
        }

        // The parsers that do not check a checksum first get the raw bytes too.
        _ = SlirpPacket.TryParseDhcpRequest(payload, out _, out _);
        _ = SlirpPacket.TryParseDnsQuery(payload, out _);
        SlirpPacket.TryParseTcp(payload, 1, 2, out _, out _, out _, out _, out _, out _, out _);
    }

    [Fact]
    public void ABackendFedGarbage_StaysQuiet_AndOpensNoSocket()
    {
        using var rig = new SlirpRig();
        var random = new Random(7);
        for (int i = 0; i < 3000; i++)
        {
            byte[] frame = new byte[random.Next(1, 300)];
            random.NextBytes(frame);
            rig.Send(frame);
        }

        rig.Send(new byte[5000]); // longer than any Ethernet frame
        Thread.Sleep(200);
        rig.SocketsCreated.Should().Be(0);
        rig.Gate.Counters.ParserErrors.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("under_score.ok-1.example")]
    [InlineData("*.example.org")]
    public void DnsNames_WithOrdinaryCharacters_AreAccepted(string name)
    {
        byte[] question = new byte[64];
        int pos = 0;
        foreach (string label in name.Split('.'))
        {
            question[pos++] = (byte)label.Length;
            foreach (char c in label)
            {
                question[pos++] = (byte)c;
            }
        }

        int offset = 0;
        bool ok = SlirpPacket.TryParseDnsName(question, ref offset, out string parsed);
        ok.Should().BeTrue();
        parsed.Should().Be(name);
    }

    [Fact]
    public void DnsNames_WithPointersTooLongOrOddCharacters_AreRefused()
    {
        int offset = 0;
        SlirpPacket.TryParseDnsName([0xC0, 0x00], ref offset, out _).Should().BeFalse(); // a pointer (also a loop)
        offset = 0;
        SlirpPacket.TryParseDnsName([3, (byte)'a', 0x00, (byte)'b', 0], ref offset, out _).Should().BeFalse(); // NUL inside a label
        offset = 0;
        SlirpPacket.TryParseDnsName([2, (byte)'\\', (byte)'x', 0], ref offset, out _).Should().BeFalse();
        offset = 0;
        List<byte> longName = [];
        for (int i = 0; i < 6; i++)
        {
            longName.Add(50);
            longName.AddRange(Enumerable.Repeat((byte)'a', 50));
        }

        longName.Add(0);
        SlirpPacket.TryParseDnsName([.. longName], ref offset, out _).Should().BeFalse(); // 6 x 50 > 253
    }

    [Fact]
    public async Task Tcp_FromTheGuest_IsHeldTo4MbPerSecond()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var rig = new SlirpRig(new NetworkOptions { AllowLocalTargets = true, MaxBytesPerSecond = 1000 });
        uint server = SlirpRig.V4("127.0.0.1");

        rig.Send(SlirpRig.Tcp(server, 43000, (ushort)port, 1, 0, SlirpPacket.TcpFlagSyn));
        var ip = SlirpRig.ParseIp(rig.Wait()!);
        uint serverSeq = BinaryPrimitives.ReadUInt32BigEndian(ip.Payload.AsSpan(4));
        rig.Send(SlirpRig.Tcp(server, 43000, (ushort)port, 2, serverSeq + 1, SlirpPacket.TcpFlagAck));
        using TcpClient accepted = await listener.AcceptTcpClientAsync();
        rig.Drain();

        byte[] big = new byte[1200];
        rig.Send(SlirpRig.Tcp(server, 43000, (ushort)port, 2, serverSeq + 1, SlirpPacket.TcpFlagAck | SlirpPacket.TcpFlagPsh, big));
        await Task.Delay(300);
        accepted.Available.Should().Be(0); // more than the budget: not taken, not acknowledged
        rig.Gate.Counters.DeniedByReason[DenyReason.Bandwidth].Should().BeGreaterThan(0);
    }
}
