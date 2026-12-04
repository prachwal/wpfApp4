using System.Text.RegularExpressions;

namespace WpfApp4.Emu.Devices.Network.Tests;

public sealed class HubAndConsentTests
{
    private static byte[] Frame(byte[] dst, byte[] src, int length = 60)
    {
        byte[] frame = new byte[length];
        dst.CopyTo(frame, 0);
        src.CopyTo(frame, 6);
        frame[12] = 0x08;
        return frame;
    }

    private static readonly byte[] MacA = [0x52, 0x54, 0x00, 0x12, 0x34, 0x56];
    private static readonly byte[] MacB = [0x52, 0x54, 0x00, 0x12, 0x34, 0x57];
    private static readonly byte[] MacC = [0x52, 0x54, 0x00, 0x12, 0x34, 0x58];
    private static readonly byte[] Broadcast = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

    private static byte[]? Receive(INetworkBackend port)
    {
        byte[] buffer = new byte[2048];
        return port.TryReceiveFrame(buffer, out int length) ? buffer[..length] : null;
    }

    [Fact]
    public void TwoPorts_ExchangeFrames_AndNothingComesBackToTheSender()
    {
        var hub = new VirtualEthernetHub();
        using var a = hub.Connect();
        using var b = hub.Connect();

        a.SendFrame(Frame(Broadcast, MacA));
        Receive(a).Should().BeNull();
        Receive(b).Should().NotBeNull();

        b.SendFrame(Frame(MacA, MacB)); // a is known now: unicast to it only
        Receive(a).Should().NotBeNull();
        Receive(b).Should().BeNull();
    }

    [Fact]
    public void UnicastGoesOnlyToTheLearnedPort_UnknownUnicastFloods()
    {
        var hub = new VirtualEthernetHub();
        using var a = hub.Connect();
        using var b = hub.Connect();
        using var c = hub.Connect();

        b.SendFrame(Frame(Broadcast, MacB)); // the hub learns B
        Receive(a);
        Receive(c);

        a.SendFrame(Frame(MacB, MacA));
        Receive(b).Should().NotBeNull();
        Receive(c).Should().BeNull();

        a.SendFrame(Frame(MacC, MacA)); // C was never seen: flooded
        Receive(b).Should().NotBeNull();
        Receive(c).Should().NotBeNull();
    }

    [Fact]
    public void FramesOfTheWrongLength_AreRejected()
    {
        var hub = new VirtualEthernetHub();
        using var a = hub.Connect();
        using var b = hub.Connect();

        a.SendFrame(new byte[13]);
        a.SendFrame(Frame(Broadcast, MacA, 1519));
        a.SendFrame([]);
        Receive(b).Should().BeNull();
        hub.RejectedFrames.Should().Be(3);

        a.SendFrame(Frame(Broadcast, MacA, 1518));
        Receive(b)!.Length.Should().Be(1518);
    }

    [Fact]
    public void AFloodFromOnePort_FillsOnlyThe64FrameQueue_AndTheOldestGo_TheOtherPortStillSends()
    {
        var hub = new VirtualEthernetHub();
        using var a = hub.Connect();
        using var b = hub.Connect();

        for (int i = 0; i < 200; i++)
        {
            byte[] frame = Frame(Broadcast, MacA);
            frame[20] = (byte)i;
            a.SendFrame(frame);
        }

        b.DroppedFrames.Should().Be(136);
        int count = 0;
        byte first = 0;
        while (Receive(b) is { } received)
        {
            if (count++ == 0)
            {
                first = received[20];
            }
        }

        count.Should().Be(64);
        first.Should().Be(136); // frames 0..135 were dropped, the newest 64 are kept

        b.SendFrame(Frame(MacA, MacB));
        Receive(a).Should().NotBeNull();
    }

    [Fact]
    public void APortMaySend5000FramesPerSecond()
    {
        long now = 5000;
        var hub = new VirtualEthernetHub(clock: () => now);
        using var a = hub.Connect();
        using var b = hub.Connect();

        for (int i = 0; i < 5100; i++)
        {
            a.SendFrame(Frame(Broadcast, MacA));
        }

        hub.RejectedFrames.Should().Be(100);
        now += 1000;
        a.SendFrame(Frame(Broadcast, MacA));
        hub.RejectedFrames.Should().Be(100);
    }

    [Fact]
    public void ADisconnectedPort_IsForgotten_AndTwoCopiesWithTheSameMacAreReportedOnce()
    {
        var audit = new RecordingAudit();
        var hub = new VirtualEthernetHub("x", audit);
        using var a = hub.Connect();
        var b = hub.Connect();

        a.SendFrame(Frame(Broadcast, MacA));
        b.SendFrame(Frame(Broadcast, MacA));
        a.SendFrame(Frame(Broadcast, MacA));
        audit.Events.Count(e => e.StartsWith("notice:Hub x", StringComparison.Ordinal)).Should().Be(1);

        b.Dispose();
        hub.PortCount.Should().Be(1);
        b.SendFrame(Frame(Broadcast, MacA));
        b.Connected.Should().BeFalse();
    }

    [Fact]
    public void TheHub_IsSharedByName_AndHasNoSocket()
    {
        var host = new NetworkHost();
        host.GetHub("lab").Should().BeSameAs(host.GetHub("LAB"));
        host.GetHub("lab").Should().NotBeSameAs(host.GetHub("other"));
    }

    [Fact]
    public void TwoMachineCopies_OnNetHub_TalkOnlyAfterEachOneAllows()
    {
        var host = new NetworkHost();
        using var one = (ConsentGatedBackend)NetworkBackendFactory.Create("net-hub", host);
        using var two = (ConsentGatedBackend)NetworkBackendFactory.Create("net-hub", host);

        one.SendFrame(Frame(Broadcast, MacA));
        Receive(two).Should().BeNull(); // nobody consented: a cable to nowhere

        one.Consent.Set(true);
        one.Name.Should().Be("net-hub");
        two.Consent.Set(false);
        one.SendFrame(Frame(Broadcast, MacA));
        Receive(two).Should().BeNull(); // the other copy has not agreed

        two.Consent.Set(true);
        one.SendFrame(Frame(Broadcast, MacA));
        Receive(two).Should().NotBeNull();
        two.SendFrame(Frame(MacA, MacB));
        Receive(one).Should().NotBeNull();

        two.Consent.Set(false);
        two.Name.Should().Be("net-none");
        two.Connected.Should().BeFalse();
        one.SendFrame(Frame(Broadcast, MacA));
        Receive(two).Should().BeNull();
    }

    [Fact]
    public void Consent_IsPerCopy_StartsOff_AndANewBackendStartsOffAgain()
    {
        var audit = new RecordingAudit();
        var host = new NetworkHost(audit: audit);
        var first = (ConsentGatedBackend)NetworkBackendFactory.Create("net-slirp", host);
        first.Consent.Granted.Should().BeFalse();
        first.Consent.Set(true);
        first.Name.Should().Be("net-slirp");
        first.Connected.Should().BeTrue();
        first.Dispose();
        audit.Events.Should().Contain("consent:net-slirp:True").And.Contain("consent:net-slirp:False");

        using var rebuilt = (ConsentGatedBackend)NetworkBackendFactory.Create("net-slirp", host);
        rebuilt.Consent.Granted.Should().BeFalse();
        rebuilt.Name.Should().Be("net-none");
    }

    [Fact]
    public void AGatedSlirpWithoutConsent_CreatesNoSocketAndNoSlirp()
    {
        int sockets = 0;
        var host = new NetworkHost(environment: new GateEnvironment { SocketFactory = (f, t, p) => { sockets++; return new System.Net.Sockets.Socket(f, t, p); } });
        using var backend = (ConsentGatedBackend)NetworkBackendFactory.Create("net-slirp", host);

        for (int i = 0; i < 100; i++)
        {
            backend.SendFrame(Frame(Broadcast, MacA));
        }

        Receive(backend).Should().BeNull();
        backend.Counters.Should().BeNull();
        sockets.Should().Be(0);
    }

    [Fact]
    public void SocketsDnsAndPing_ExistOnlyInHostNetworkGate()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "WpfApp4.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        directory.Should().NotBeNull("the repository root must be found from the test folder");
        string source = Path.Combine(directory!, "src", "Emulation", "WpfApp4.Emu.Devices.Network");
        var forbidden = new Regex(@"new\s+Socket\s*\(|TcpClient|UdpClient|TcpListener|new\s+Ping\s*\(|\bDns\.|\.Listen\s*\(|\.Bind\s*\(|\.Accept(Async)?\s*\(|NetworkStream", RegexOptions.Compiled);

        foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            if (Path.GetFileName(file) == "HostNetworkGate.cs")
            {
                continue;
            }

            forbidden.IsMatch(File.ReadAllText(file)).Should().BeFalse($"{Path.GetFileName(file)} must go through HostNetworkGate for every socket, lookup and ping");
        }
    }
}
