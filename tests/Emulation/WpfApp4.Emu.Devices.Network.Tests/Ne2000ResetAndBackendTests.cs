namespace WpfApp4.Emu.Devices.Network.Tests;

/// <summary>DP8390D reset-status rules and the net-none backend (T16 stage 4).</summary>
public sealed class Ne2000ResetAndBackendTests
{
    private const ushort Base = 0x300;
    private static Ne2000 Nic(INetworkBackend? backend = null, Action? raise = null) => new(backend ?? NullNetworkBackend.Instance, raise, null, Base, 10);

    [Fact]
    public void StopCommandSetsRst_AndStartCommandClearsIt()
    {
        using var nic = Nic();
        nic.Out(Base, 0x21); // stop
        (nic.In(Base + 7) & 0x80).Should().Be(0x80);
        nic.Out(Base, 0x22); // start
        (nic.In(Base + 7) & 0x80).Should().Be(0);
    }

    [Fact]
    public void WritingIsrDoesNotClearRst_ButClearsTheOtherBits()
    {
        using var nic = Nic();
        nic.Out(Base, 0x21);
        nic.Out(Base + 7, 0xFF);
        nic.In(Base + 7).Should().Be(0x80);
    }

    [Fact]
    public void ImrBit7IsNotStored_SoRstNeverRaisesTheIrq()
    {
        var raised = 0;
        using var nic = Nic(raise: () => raised++);
        nic.Out(Base, 0x21); // page 0, stop
        nic.Out(Base + 0x0F, 0xFF);
        nic.In(Base + 7).Should().Be(0x80);
        raised.Should().Be(0);
        nic.Out(Base, 0xA1); // page 2: IMR reads back the written value without bit 7
        nic.In(Base + 0x0F).Should().Be(0x7F);
    }

    [Fact]
    public void NullBackend_DropsOutgoingFrames_AndNeverDeliversOne()
    {
        var backend = NullNetworkBackend.Instance;
        backend.Connected.Should().BeFalse();
        backend.Name.Should().Be("net-none");
        backend.SendFrame(new byte[60]);
        backend.TryReceiveFrame(new byte[2048], out var length).Should().BeFalse();
        length.Should().Be(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("net-none")]
    [InlineData("NET-NONE")]
    public void Factory_GivesTheNullBackend_ForNetNone(string? kind) => NetworkBackendFactory.Create(kind).Should().BeSameAs(NullNetworkBackend.Instance);

    [Theory]
    [InlineData("net-slirp")]
    [InlineData("net-hub")]
    [InlineData("NET-HUB")]
    public void Factory_GivesAConsentGatedBackend_ForHubAndSlirp_ThatStartsAsACableToNowhere(string kind)
    {
        NetworkBackendFactory.IsKnown(kind).Should().BeTrue();
        using var backend = (ConsentGatedBackend)NetworkBackendFactory.Create(kind, new NetworkHost());
        backend.Name.Should().Be("net-none");
        backend.Connected.Should().BeFalse();
        backend.Consent.Granted.Should().BeFalse();
    }

    [Fact]
    public void Factory_RefusesUnknownKinds()
    {
        NetworkBackendFactory.IsKnown("net-wifi").Should().BeFalse();
        var act = () => NetworkBackendFactory.Create("net-wifi");
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FramesSentWithNetNone_AreCountedByTheCard_ButGoNowhere()
    {
        using var nic = Nic();
        nic.Out(Base, 0x22);
        nic.Out(Base + 4, 0x40); // TPSR
        nic.Out(Base + 5, 60);
        nic.Out(Base + 6, 0);
        nic.Out(Base, 0x26); // start + transmit
        nic.Stats.TxPackets.Should().Be(1);
        nic.Backend.Connected.Should().BeFalse();
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(0);
    }
}
