namespace WpfApp4.Emu.Devices.Network.Tests;

public sealed class Ne2000StateTests
{
    private const ushort Port = 0x300;
    private static readonly byte[] Mac = [0x52, 0x54, 0, 0x12, 0x34, 0x56];

    [Fact]
    public void RestoreResumesRemoteDmaAndPreservesRegistersIrqAndStatistics()
    {
        int raised = 0, cleared = 0;
        using var nic = new Ne2000(NullNetworkBackend.Instance, () => raised++, () => cleared++);
        nic.Out(Port, 0x22);
        nic.Out(Port + 0x0F, 0x40); // remote DMA completion IRQ
        nic.Out(Port + 0x08, 0); nic.Out(Port + 0x09, 0x40);
        nic.Out(Port + 0x0A, 3); nic.Out(Port + 0x0B, 0);
        nic.Out(Port, 0x12);
        nic.Out(Port + 0x10, 0xA1);
        nic.Out(Port + 0x10, 0xB2);
        nic.Out(Port + 0x10, 0xC3);
        Assert.Equal(1, raised);
        nic.Out(Port, 0x62);
        nic.Out(Port + 1, 0xAB); nic.Out(Port + 8, 0xCD);
        nic.Out(Port, 0x22);
        nic.Out(Port + 4, 0x40); nic.Out(Port + 5, 60); nic.Out(Port + 6, 0);
        nic.Out(Port, 0x26);
        var saved = nic.CaptureState();
        Assert.True(saved.Stats.TxPackets > 0);

        nic.Reset();
        int beforeRaise = raised, beforeClear = cleared;
        nic.RestoreState(saved);
        Assert.Equal(beforeRaise, raised);
        Assert.Equal(beforeClear, cleared);
        var restored = nic.CaptureState();
        Assert.Equal(saved.Sram, restored.Sram);
        Assert.Equal(saved.PhysicalAddress, restored.PhysicalAddress);
        Assert.Equal(saved.MulticastAddress, restored.MulticastAddress);
        Assert.Equal(saved.Stats, restored.Stats);
        Assert.True(restored.IrqAsserted);
        nic.Out(Port + 7, 0x40);
        Assert.Equal(beforeClear + 1, cleared);

        nic.Out(Port + 8, 0); nic.Out(Port + 9, 0x40);
        Assert.Equal(0xA1, nic.In(Port + 0x10));
        Assert.Equal(0xB2, nic.In(Port + 0x10));
        Assert.Equal(0xC3, nic.In(Port + 0x10));
    }

    [Fact]
    public void RestoreRejectsMismatchedOrMalformedStateWithoutChangingCard()
    {
        using var nic = new Ne2000(NullNetworkBackend.Instance);
        var saved = nic.CaptureState();
        nic.Out(Port, 0x62); nic.Out(Port + 1, 0x42);
        var before = nic.CaptureState();
        foreach (var bad in new[]
        {
            saved with { BasePort = 0x320 }, saved with { Irq = 5 },
            saved with { MacAddress = [1, 2, 3, 4, 5, 6] }, saved with { Sram = [] },
            saved with { PhysicalAddress = [] }, saved with { MulticastAddress = [] },
            saved with { IrqAsserted = true }, saved with { InterruptMask = 0x80 }
        })
            Assert.Throws<InvalidDataException>(() => nic.RestoreState(bad));
        var after = nic.CaptureState();
        Assert.Equal(before.Command, after.Command);
        Assert.Equal(before.PhysicalAddress, after.PhysicalAddress);
        Assert.Equal(before.Sram, after.Sram);
        Ne2000.ValidateState(saved, Port, 12, Mac);
    }

    [Fact]
    public void GatedBackendIsDisconnectedOnRestoreWithoutChangingItOnCapture()
    {
        using var backend = new ConsentGatedBackend(NetworkBackendFactory.NetHub, new NetworkHost(), "snapshot-test");
        using var nic = new Ne2000(backend);
        backend.Consent.Set(true);
        Assert.True(backend.Connected);
        var saved = nic.CaptureState();
        Assert.True(backend.Consent.Granted);
        nic.RestoreState(saved);
        Assert.False(backend.Consent.Granted);
        Assert.False(backend.Connected);
    }

    [Fact]
    public void UngatedExternalBackendCannotBeCapturedOrRestored()
    {
        using var isolated = new Ne2000(NullNetworkBackend.Instance);
        var saved = isolated.CaptureState();
        using var nic = new Ne2000(new VirtualEthernetHub().Connect());
        Assert.False(nic.CanCaptureState);
        Assert.Throws<NotSupportedException>(() => nic.CaptureState());
        Assert.Throws<NotSupportedException>(() => nic.RestoreState(saved));
    }
}
