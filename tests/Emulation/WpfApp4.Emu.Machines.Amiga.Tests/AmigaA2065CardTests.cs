using System.Buffers.Binary;
using WpfApp4.Emu.Machines.Amiga;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaA2065CardTests
{
    [Fact]
    public void AutoconfigReportsA2065IdentityAndConfiguresBaseAddress()
    {
        var card = new AmigaA2065Card();

        Assert.True(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0xCF, card.ReadAutoconfigByte(0xE80000)); // ERT_ZORROII | 64 KiB
        Assert.Equal(0x1F, card.ReadAutoconfigByte(0xE80002));
        Assert.Equal(0x8F, card.ReadAutoconfigByte(0xE80004)); // ~0x7 = 0x8
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80006)); // ~0x0 = 0xF
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80010)); // Mfg 0x0202 inverted
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80012));
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80014));
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80016));

        card.WriteAutoconfigByte(0xE8004A, 0xA0);
        card.WriteAutoconfigByte(0xE80048, 0xE0);

        Assert.True(card.Configured);
        Assert.False(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0xEA0000u, card.BaseAddress);
    }

    [Fact]
    public void LanceInitStartAndLoopbackTransmitDeliverFrameToRxRingAndRaiseIrq()
    {
        var card = new AmigaA2065Card();
        card.WriteAutoconfigByte(0xE8004A, 0xA0);
        card.WriteAutoconfigByte(0xE80048, 0xE0);
        uint baseAddr = card.BaseAddress;

        // Init block at SRAM offset 0x0100: loopback mode, MAC, 1 RX desc at 0x0200, 1 TX desc at 0x0300
        card.WriteWordBigEndian(baseAddr + 0x8100, 0x0004); // MODE = LOOP
        byte[] mac = [0x00, 0x80, 0x10, 0xAA, 0xBB, 0xCC];
        for (int i = 0; i < 6; i++)
            card.WriteByte((uint)(baseAddr + 0x8102 + i), mac[i]);
        card.WriteWordBigEndian(baseAddr + 0x8110, 0x0200); // RDRA lo
        card.WriteWordBigEndian(baseAddr + 0x8112, 0x0000); // RLEN=0 -> 1 desc
        card.WriteWordBigEndian(baseAddr + 0x8114, 0x0300); // TDRA lo
        card.WriteWordBigEndian(baseAddr + 0x8116, 0x0000); // TLEN=0 -> 1 desc

        // RX descriptor at 0x0200 -> buffer 0x0400, size 64 bytes, OWN=1
        card.WriteWordBigEndian(baseAddr + 0x8200, 0x0400);
        card.WriteWordBigEndian(baseAddr + 0x8202, 0x8000);
        card.WriteWordBigEndian(baseAddr + 0x8204, unchecked((ushort)-64));

        // TX descriptor at 0x0300 -> buffer 0x0500, size 14 bytes, OWN=1
        byte[] payload = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x80, 0x10, 0xAA, 0xBB, 0xCC, 0x08, 0x00];
        for (int i = 0; i < payload.Length; i++)
            card.WriteByte((uint)(baseAddr + 0x8500 + i), payload[i]);
        card.WriteWordBigEndian(baseAddr + 0x8300, 0x0500);
        card.WriteWordBigEndian(baseAddr + 0x8302, 0x8300); // OWN | STP | ENP
        card.WriteWordBigEndian(baseAddr + 0x8304, unchecked((ushort)-payload.Length));

        byte[]? txCaptured = null;
        card.FrameTransmitted = f => txCaptured = f;

        // CSR1 = 0x0100, CSR2 = 0x0000
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RapOffset, 1);
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RdpOffset, 0x0100);
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RapOffset, 2);
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RdpOffset, 0x0000);

        // CSR0: INIT | INEA
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RapOffset, 0);
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RdpOffset, 0x0041);
        Assert.True((card.Csr0 & 0x0100) != 0); // IDON
        Assert.True(card.IrqAsserted);
        Assert.Equal(mac, card.MacAddress.ToArray());

        // STRT | TDMD | INEA
        card.WriteWordBigEndian(baseAddr + AmigaA2065Card.RdpOffset, 0x014A); // ack IDON + STRT + TDMD + INEA

        Assert.NotNull(txCaptured);
        Assert.Equal(payload, txCaptured);
        Assert.True((card.Csr0 & 0x0200) != 0); // TINT
        Assert.True((card.Csr0 & 0x0400) != 0); // RINT (loopback)
        Assert.Equal(payload.Length, BinaryPrimitives.ReadUInt16BigEndian(card.OnboardRam.Slice(0x0206, 2)));
        Assert.Equal(payload, card.OnboardRam.Slice(0x0400, payload.Length).ToArray());
    }
}
