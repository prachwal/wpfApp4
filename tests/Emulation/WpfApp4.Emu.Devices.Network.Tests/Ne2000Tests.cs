using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Emu.Devices.Network.Tests;

public sealed class Ne2000Tests
{
    private const ushort BasePort = 0x300;

    private const int RegCr = 0x00;
    private const int RegPstart = 0x01;
    private const int RegPstop = 0x02;
    private const int RegBnry = 0x03;
    private const int RegTpsr = 0x04;
    private const int RegTsr = 0x04;
    private const int RegTbcr0 = 0x05;
    private const int RegTbcr1 = 0x06;
    private const int RegIsr = 0x07;
    private const int RegRsar0 = 0x08;
    private const int RegRsar1 = 0x09;
    private const int RegRbcr0 = 0x0A;
    private const int RegRbcr1 = 0x0B;
    private const int RegRcr = 0x0C;
    private const int RegRsr = 0x0C;
    private const int RegTcr = 0x0D;
    private const int RegDcr = 0x0E;
    private const int RegImr = 0x0F;
    private const int RegCntr2 = 0x0F;
    private const int RegRemoteDma = 0x10;
    private const int RegReset = 0x1F;

    private const int Page1Par0 = 0x01;
    private const int Page1Curr = 0x07;
    private const int Page1Mar0 = 0x08;

    private const byte CrStp = 0x01;
    private const byte CrSta = 0x02;
    private const byte CrTxp = 0x04;
    private const byte CrRdRead = 0x08;
    private const byte CrRdWrite = 0x10;
    private const byte CrRdAbort = 0x20;
    private const byte CrPage0 = 0x00;
    private const byte CrPage1 = 0x40;
    private const byte CrPage2 = 0x80;

    private const byte IsrPrx = 0x01;
    private const byte IsrPtx = 0x02;
    private const byte IsrOvw = 0x10;
    private const byte IsrRdc = 0x40;
    private const byte IsrRst = 0x80;

    private const byte TsrPtx = 0x01;

    private const byte RsrPrx = 0x01;
    private const byte RsrPhy = 0x20;

    private const byte RcrAb = 0x04;
    private const byte RcrAm = 0x08;
    private const byte RcrPro = 0x10;
    private const byte RcrMon = 0x20;

    private const byte TcrInternalLoopback = 0x02;
    private const byte DcrWts = 0x01;

    private static readonly byte[] LocalMac = [0x52, 0x54, 0x00, 0x12, 0x34, 0x56];
    private static readonly byte[] PeerMac = [0x02, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE];
    private static readonly byte[] OtherUnicastMac = [0x02, 0x11, 0x22, 0x33, 0x44, 0x55];
    private static readonly byte[] BroadcastMac = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    private static readonly byte[] MulticastMac = [0x01, 0x00, 0x5E, 0x01, 0x02, 0x03];

    [Fact]
    public void ResetPortRead_ShouldSetIsrRstAndResetDp8390State_WhenReadFromBasePlus0x1F()
    {
        // Arrange
        using var nic = CreateNic();
        ConfigureSampleRegisters(nic);

        // Act
        byte portValue = nic.In((ushort)(BasePort + RegReset));

        // Assert
        portValue.Should().Be(0xFF);
        AssertDp8390ResetState(nic);
    }

    [Fact]
    public void ResetPortWrite_ShouldSetIsrRstClearIrqAndResetDp8390State_WhenWrittenToBasePlus0x1F()
    {
        // Arrange
        int raiseCount = 0;
        int clearCount = 0;
        using var nic = CreateNic(raiseIrq: () => raiseCount++, clearIrq: () => clearCount++);
        ConfigureSampleRegisters(nic);

        // Wywołaj przerwanie przed resetem (TX z włączonym IMR).
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegImr), IsrPtx);
        nic.Out((ushort)(BasePort + RegTbcr0), 60);
        nic.Out((ushort)(BasePort + RegTbcr1), 0);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta | CrTxp);
        raiseCount.Should().Be(1);

        // Act
        nic.Out((ushort)(BasePort + RegReset), 0x00);

        // Assert
        clearCount.Should().Be(1);
        AssertDp8390ResetState(nic);
    }

    [Fact]
    public void RemoteDmaReadProm_ShouldReturnDoubledMacAndSignatureAndSetIsrRdc_When8BitMode()
    {
        // Arrange
        using var nic = CreateNic();
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), 0x00); // WTS = 0 (8-bit)
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegRsar0), 0x00);
        nic.Out((ushort)(BasePort + RegRsar1), 0x00);
        nic.Out((ushort)(BasePort + RegRbcr0), 32);
        nic.Out((ushort)(BasePort + RegRbcr1), 0x00);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdRead | CrSta);

        byte[] prom = new byte[32];

        // Act
        for (int i = 0; i < 31; i++)
            prom[i] = nic.In((ushort)(BasePort + RegRemoteDma));

        byte isrBeforeLast = nic.In((ushort)(BasePort + RegIsr));
        prom[31] = nic.In((ushort)(BasePort + RegRemoteDma));
        byte isrAfterLast = nic.In((ushort)(BasePort + RegIsr));
        byte crAfterLast = nic.In((ushort)(BasePort + RegCr));

        // Assert
        (isrBeforeLast & IsrRdc).Should().Be(0);
        (isrAfterLast & IsrRdc).Should().Be(IsrRdc);
        (crAfterLast & 0x38).Should().Be(CrRdAbort);

        for (int i = 0; i < 6; i++)
        {
            prom[2 * i].Should().Be(LocalMac[i]);
            prom[2 * i + 1].Should().Be(LocalMac[i]);
        }

        prom[12..28].Should().AllBeEquivalentTo((byte)0x00);
        prom[28..32].Should().AllBeEquivalentTo((byte)0x57);
    }

    [Fact]
    public void RemoteDmaReadProm_ShouldReturnDoubledMacWordsAndSignatureAndSetIsrRdc_When16BitMode()
    {
        // Arrange
        using var nic = CreateNic();
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), DcrWts); // WTS = 1 (16-bit)
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegRsar0), 0x00);
        nic.Out((ushort)(BasePort + RegRsar1), 0x00);
        nic.Out((ushort)(BasePort + RegRbcr0), 32);
        nic.Out((ushort)(BasePort + RegRbcr1), 0x00);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdRead | CrSta);

        ushort[] words = new ushort[16];

        // Act
        for (int i = 0; i < 15; i++)
            words[i] = nic.InWord((ushort)(BasePort + RegRemoteDma));

        byte isrBeforeLast = nic.In((ushort)(BasePort + RegIsr));
        words[15] = nic.InWord((ushort)(BasePort + RegRemoteDma));
        byte isrAfterLast = nic.In((ushort)(BasePort + RegIsr));

        // Assert
        (isrBeforeLast & IsrRdc).Should().Be(0);
        (isrAfterLast & IsrRdc).Should().Be(IsrRdc);

        for (int i = 0; i < 6; i++)
        {
            ushort expectedWord = (ushort)(LocalMac[i] | (LocalMac[i] << 8));
            words[i].Should().Be(expectedWord);
        }

        words[6..14].Should().AllBeEquivalentTo((ushort)0x0000);
        words[14].Should().Be(0x5757);
        words[15].Should().Be(0x5757);
    }

    [Fact]
    public void RemoteDmaReadProm_ShouldAdvanceRsarByTwoAndReturnMacBytes_When8BitPortReadWithDcrWtsSet()
    {
        // Arrange
        using var nic = CreateNic();
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), DcrWts); // WTS = 1 (16-bit DMA mode)
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegRsar0), 0x00);
        nic.Out((ushort)(BasePort + RegRsar1), 0x00);
        nic.Out((ushort)(BasePort + RegRbcr0), 32);
        nic.Out((ushort)(BasePort + RegRbcr1), 0x00);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdRead | CrSta);

        byte[] prom = new byte[16];

        // Act
        for (int i = 0; i < prom.Length; i++)
            prom[i] = nic.In((ushort)(BasePort + RegRemoteDma));

        // Assert
        prom[..6].Should().Equal(LocalMac);
        prom[6..14].Should().AllBeEquivalentTo((byte)0x00);
        prom[14].Should().Be(0x57);
        prom[15].Should().Be(0x57);
        (nic.In((ushort)(BasePort + RegIsr)) & IsrRdc).Should().Be(IsrRdc);
    }

    [Fact]
    public void RemoteDmaSram_ShouldRoundTripDataAndSetIsrRdc_When8BitAnd16BitModes()
    {
        // Arrange
        using var nic = CreateNic();
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);

        byte[] pattern8 = [0x10, 0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87, 0x98, 0xA9, 0xBA, 0xCB];
        byte[] pattern16 = [0xDE, 0xAD, 0xBE, 0xEF, 0xCA, 0xFE, 0xBA, 0xBE, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0];

        // Act
        WriteRemoteDma8(nic, 0x4000, pattern8);
        byte isrAfterWrite8 = nic.In((ushort)(BasePort + RegIsr));
        byte[] readBack8 = ReadRemoteDma8(nic, 0x4000, pattern8.Length);
        byte isrAfterRead8 = nic.In((ushort)(BasePort + RegIsr));

        WriteRemoteDma16(nic, 0x7FF0, pattern16);
        byte isrAfterWrite16 = nic.In((ushort)(BasePort + RegIsr));
        byte[] readBack16 = ReadRemoteDma16(nic, 0x7FF0, pattern16.Length);
        byte isrAfterRead16 = nic.In((ushort)(BasePort + RegIsr));

        // Assert
        (isrAfterWrite8 & IsrRdc).Should().Be(IsrRdc);
        (isrAfterRead8 & IsrRdc).Should().Be(IsrRdc);
        readBack8.Should().Equal(pattern8);

        (isrAfterWrite16 & IsrRdc).Should().Be(IsrRdc);
        (isrAfterRead16 & IsrRdc).Should().Be(IsrRdc);
        readBack16.Should().Equal(pattern16);
    }

    [Fact]
    public void RemoteDmaProbeBelowSram_ShouldIgnoreWritesAndReturn0xFF_WhenAccessing0x2000To0x3FFF()
    {
        // Arrange
        using var nic = CreateNic();
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);

        byte[] sramSentinel = [0xAA, 0xBB, 0xCC, 0xDD];
        byte[] probePayload = [0x12, 0x34, 0x56, 0x78];
        WriteRemoteDma8(nic, 0x4000, sramSentinel);
        WriteRemoteDma8(nic, 0x6000, sramSentinel);

        // Act
        WriteRemoteDma8(nic, 0x2000, probePayload);
        byte[] read8 = ReadRemoteDma8(nic, 0x2000, 4);

        WriteRemoteDma16(nic, 0x3FFC, probePayload);
        byte[] read16 = ReadRemoteDma16(nic, 0x3FFC, 4);

        byte[] sramAt4000 = ReadRemoteDma8(nic, 0x4000, sramSentinel.Length);
        byte[] sramAt6000 = ReadRemoteDma8(nic, 0x6000, sramSentinel.Length);

        // Assert
        read8.Should().AllBeEquivalentTo((byte)0xFF);
        read16.Should().AllBeEquivalentTo((byte)0xFF);
        sramAt4000.Should().Equal(sramSentinel);
        sramAt6000.Should().Equal(sramSentinel);
    }

    [Fact]
    public void RegisterPages_ShouldSwitchBetweenPage0Page1AndPage2_WhenCrPageBitsChange()
    {
        // Arrange
        using var nic = CreateNic();
        byte[] expectedPar = [0x11, 0x22, 0x33, 0x44, 0x55, 0x66];
        byte[] expectedMar = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7];

        // Act - Page 0 writes
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegPstart), 0x46);
        nic.Out((ushort)(BasePort + RegPstop), 0x80);
        nic.Out((ushort)(BasePort + RegBnry), 0x48);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegRcr), 0x0C);
        nic.Out((ushort)(BasePort + RegTcr), 0x02);
        nic.Out((ushort)(BasePort + RegDcr), 0x49);
        nic.Out((ushort)(BasePort + RegImr), 0x1F);

        // Page 1 writes & readback
        nic.Out((ushort)(BasePort + RegCr), CrPage1 | CrRdAbort | CrSta);
        for (int i = 0; i < 6; i++)
            nic.Out((ushort)(BasePort + Page1Par0 + i), expectedPar[i]);
        nic.Out((ushort)(BasePort + Page1Curr), 0x4A);
        for (int i = 0; i < 8; i++)
            nic.Out((ushort)(BasePort + Page1Mar0 + i), expectedMar[i]);

        byte[] actualPar = new byte[6];
        for (int i = 0; i < 6; i++)
            actualPar[i] = nic.In((ushort)(BasePort + Page1Par0 + i));
        byte actualCurr = nic.In((ushort)(BasePort + Page1Curr));
        byte[] actualMar = new byte[8];
        for (int i = 0; i < 8; i++)
            actualMar[i] = nic.In((ushort)(BasePort + Page1Mar0 + i));

        // Page 2 readback
        nic.Out((ushort)(BasePort + RegCr), CrPage2 | CrRdAbort | CrSta);
        byte page2Pstart = nic.In((ushort)(BasePort + RegPstart));
        byte page2Pstop = nic.In((ushort)(BasePort + RegPstop));
        byte page2Tpsr = nic.In((ushort)(BasePort + RegTpsr));
        byte page2Rcr = nic.In((ushort)(BasePort + RegRcr));
        byte page2Tcr = nic.In((ushort)(BasePort + RegTcr));
        byte page2Dcr = nic.In((ushort)(BasePort + RegDcr));
        byte page2Imr = nic.In((ushort)(BasePort + RegImr));

        // Back to Page 0
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        byte page0Bnry = nic.In((ushort)(BasePort + RegBnry));

        // Assert
        actualPar.Should().Equal(expectedPar);
        actualCurr.Should().Be(0x4A);
        actualMar.Should().Equal(expectedMar);

        page2Pstart.Should().Be(0x46);
        page2Pstop.Should().Be(0x80);
        page2Tpsr.Should().Be(0x40);
        page2Rcr.Should().Be(0x0C);
        page2Tcr.Should().Be(0x02);
        page2Dcr.Should().Be(0x49);
        page2Imr.Should().Be(0x1F);

        page0Bnry.Should().Be(0x48);
    }

    [Fact]
    public void Transmit_ShouldSendShortFramePaddedTo60BytesAndUpdateState_WhenCrTxpSetAndNotStopped()
    {
        // Arrange
        var hub = new VirtualEthernetHub("tx-pad-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        byte[] shortFrame = BuildFrame(PeerMac, LocalMac, 24, fillSeed: 0x31);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        WriteRemoteDma8(nic, 0x4000, shortFrame);
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegTbcr0), (byte)shortFrame.Length);
        nic.Out((ushort)(BasePort + RegTbcr1), 0x00);

        Span<byte> rxBuffer = stackalloc byte[128];

        // Act
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta | CrTxp);

        // Assert
        peerBackend.TryReceiveFrame(rxBuffer, out int receivedLen).Should().BeTrue();
        receivedLen.Should().Be(60);
        rxBuffer[..24].ToArray().Should().Equal(shortFrame);
        rxBuffer[24..60].ToArray().Should().AllBeEquivalentTo((byte)0x00);

        nic.In((ushort)(BasePort + RegTsr)).Should().Be(TsrPtx);
        (nic.In((ushort)(BasePort + RegIsr)) & IsrPtx).Should().Be(IsrPtx);
        (nic.In((ushort)(BasePort + RegCr)) & CrTxp).Should().Be(0);
        nic.Stats.TxPackets.Should().Be(1);
        nic.Stats.TxBytes.Should().Be(60);
    }

    [Fact]
    public void Transmit_ShouldNotSend_WhenCrStpIsSet()
    {
        // Arrange
        var hub = new VirtualEthernetHub("tx-stop-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        byte[] frame = BuildFrame(PeerMac, LocalMac, 64);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        WriteRemoteDma8(nic, 0x4000, frame);
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegTbcr0), 64);
        nic.Out((ushort)(BasePort + RegTbcr1), 0);

        Span<byte> rxBuffer = stackalloc byte[128];

        // Act
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrStp | CrTxp);

        // Assert
        peerBackend.TryReceiveFrame(rxBuffer, out int receivedLen).Should().BeFalse();
        receivedLen.Should().Be(0);
        (nic.In((ushort)(BasePort + RegIsr)) & IsrPtx).Should().Be(0);
        nic.Stats.TxPackets.Should().Be(0);
        nic.Stats.TxBytes.Should().Be(0);
    }

    [Fact]
    public void Transmit_ShouldLoopBackFrameIntoRxRingWithoutSendingToBackend_WhenTcrLoopbackSet()
    {
        // Arrange
        var hub = new VirtualEthernetHub("tx-loopback-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: 0x46, curr: 0x47, rcr: 0x00, par: LocalMac);
        nic.Out((ushort)(BasePort + RegTcr), TcrInternalLoopback);

        byte[] frame = BuildFrame(LocalMac, LocalMac, 64, fillSeed: 0x55);
        WriteRemoteDma8(nic, 0x4000, frame);
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegTbcr0), 64);
        nic.Out((ushort)(BasePort + RegTbcr1), 0);

        Span<byte> peerBuffer = stackalloc byte[128];

        // Act
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta | CrTxp);

        // Assert
        peerBackend.TryReceiveFrame(peerBuffer, out int peerLen).Should().BeFalse();
        peerLen.Should().Be(0);

        byte isr = nic.In((ushort)(BasePort + RegIsr));
        (isr & (IsrPtx | IsrPrx)).Should().Be(IsrPtx | IsrPrx);
        nic.Stats.TxPackets.Should().Be(1);
        nic.Stats.TxBytes.Should().Be(64);
        nic.Stats.RxPackets.Should().Be(1);
        nic.Stats.RxBytes.Should().Be(64);

        byte[] ringBytes = ReadRemoteDma8(nic, 0x4700, 4 + 64 + 4);
        ringBytes[0].Should().Be(RsrPrx);
        ringBytes[1].Should().Be(0x48);
        ringBytes[2].Should().Be(68);
        ringBytes[3].Should().Be(0);
        ringBytes[4..68].Should().Equal(frame);
        ringBytes[68..72].Should().AllBeEquivalentTo((byte)0x00);
    }

    [Fact]
    public void Advance_ShouldReceiveShortAndLongFramesWithHeaderAndFcsLength_WhenValidFramesArrive()
    {
        // Arrange
        var hub = new VirtualEthernetHub("rx-basic-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: 0x46, curr: 0x47, rcr: 0x00, par: LocalMac);
        byte[] shortFrame = BuildFrame(LocalMac, PeerMac, 42, fillSeed: 0x10);
        byte[] longFrame = BuildFrame(LocalMac, PeerMac, 300, fillSeed: 0x70);

        // Act - krótka ramka (< 60 B): totalLen = Max(60, 42) + 4 = 64
        peerBackend.SendFrame(shortFrame);
        nic.Advance(1000);

        byte isrAfterFirst = nic.In((ushort)(BasePort + RegIsr));
        byte rsrAfterFirst = nic.In((ushort)(BasePort + RegRsr));
        byte[] firstRingEntry = ReadRemoteDma8(nic, 0x4700, 4 + 64);

        // Act - długa ramka (300 B): totalLen = 300 + 4 = 304 (0x0130), zajmuje 2 strony (0x48..0x49)
        peerBackend.SendFrame(longFrame);
        nic.Advance(1000);

        byte[] secondRingEntry = ReadRemoteDma8(nic, 0x4800, 4 + 304);

        // Assert
        (isrAfterFirst & IsrPrx).Should().Be(IsrPrx);
        rsrAfterFirst.Should().Be(RsrPrx);

        firstRingEntry[0].Should().Be(RsrPrx);
        firstRingEntry[1].Should().Be(0x48);
        firstRingEntry[2].Should().Be(64);
        firstRingEntry[3].Should().Be(0);
        firstRingEntry[4..46].Should().Equal(shortFrame);
        firstRingEntry[46..68].Should().AllBeEquivalentTo((byte)0x00);

        secondRingEntry[0].Should().Be(RsrPrx);
        secondRingEntry[1].Should().Be(0x4A);
        secondRingEntry[2].Should().Be(0x30);
        secondRingEntry[3].Should().Be(0x01);
        secondRingEntry[4..304].Should().Equal(longFrame);
        secondRingEntry[304..308].Should().AllBeEquivalentTo((byte)0x00);

        nic.Stats.RxPackets.Should().Be(2);
        nic.Stats.RxBytes.Should().Be(342);
    }

    [Fact]
    public void Advance_ShouldWrapRingAcrossPstopToPstart_WhenFrameCrossesBoundary()
    {
        // Arrange
        var hub = new VirtualEthernetHub("rx-wrap-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        // Pierścień 0x46..0x4C (6 stron), BNRY = 0x4A, CURR = 0x4B -> ramka 300 B (2 strony) zawinie przez 0x4C -> 0x46.
        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x4C, bnry: 0x4A, curr: 0x4B, rcr: 0x00, par: LocalMac);
        byte[] frame = BuildFrame(LocalMac, PeerMac, 300, fillSeed: 0x22);

        // Act
        peerBackend.SendFrame(frame);
        nic.Advance(1000);

        // Assert
        byte currAfter = ReadCurrPage1(nic);
        currAfter.Should().Be(0x47);

        byte[] partBeforeWrap = ReadRemoteDma8(nic, 0x4B00, 256);
        byte[] partAfterWrap = ReadRemoteDma8(nic, 0x4600, 52); // 4 (hdr) + 304 (totalLen) - 256 = 52
        byte[] combined = [.. partBeforeWrap, .. partAfterWrap];

        combined[0].Should().Be(RsrPrx);
        combined[1].Should().Be(0x47);
        combined[2].Should().Be(0x30);
        combined[3].Should().Be(0x01);
        combined[4..304].Should().Equal(frame);
        combined[304..308].Should().AllBeEquivalentTo((byte)0x00);
    }

    [Fact]
    public void Advance_ShouldSetIsrOvwAndIncrementDroppedRxPackets_WhenBnryBlocksCurr()
    {
        // Arrange
        var hub = new VirtualEthernetHub("rx-overflow-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        // Pierścień 0x46..0x4A (4 strony), BNRY = 0x46, CURR = 0x49 (usedPages=3, freePages=1 <= neededPages=1 -> OVW).
        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x4A, bnry: 0x46, curr: 0x49, rcr: 0x00, par: LocalMac);
        byte[] frame = BuildFrame(LocalMac, PeerMac, 64);

        // Act
        peerBackend.SendFrame(frame);
        nic.Advance(1000);

        // Assert
        (nic.In((ushort)(BasePort + RegIsr)) & IsrOvw).Should().Be(IsrOvw);
        ReadCurrPage1(nic).Should().Be(0x49);
        nic.Stats.DroppedRxPackets.Should().Be(1);
        nic.Stats.RxPackets.Should().Be(0);

        // CNTR2 zlicza utracone ramki i zeruje się przy odczycie.
        nic.In((ushort)(BasePort + RegCntr2)).Should().Be(1);
        nic.In((ushort)(BasePort + RegCntr2)).Should().Be(0);
    }

    [Theory]
    [InlineData(0x46, 0x46, 0x47)]
    [InlineData(0x46, 0x47, 0x48)]
    public void Advance_ShouldReceiveFrame_WhenUsingBothCurrEqualsBnryAndCurrEqualsBnryPlusOneConventions(
        byte bnry,
        byte initialCurr,
        byte expectedNextCurr)
    {
        // Arrange
        var hub = new VirtualEthernetHub($"rx-conv-{bnry}-{initialCurr}");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: bnry, curr: initialCurr, rcr: 0x00, par: LocalMac);
        byte[] frame = BuildFrame(LocalMac, PeerMac, 64, fillSeed: 0x44);

        // Act
        peerBackend.SendFrame(frame);
        nic.Advance(1000);

        // Assert
        ReadCurrPage1(nic).Should().Be(expectedNextCurr);
        nic.Stats.RxPackets.Should().Be(1);

        byte[] entry = ReadRemoteDma8(nic, (ushort)(initialCurr << 8), 4 + 64);
        entry[0].Should().Be(RsrPrx);
        entry[1].Should().Be(expectedNextCurr);
        entry[2].Should().Be(68);
        entry[3].Should().Be(0);
        entry[4..68].Should().Equal(frame);
    }

    [Fact]
    public void Advance_ShouldFilterUnicastBroadcastMulticastPromiscuousAndMonitorModes_AccordingToRcr()
    {
        // Arrange
        var hub = new VirtualEthernetHub("rx-rcr-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        using var nic = CreateNic(nicBackend);

        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: 0x46, curr: 0x47, rcr: 0x00, par: LocalMac);

        byte[] matchingUnicast = BuildFrame(LocalMac, PeerMac, 64, fillSeed: 0x01);
        byte[] otherUnicast = BuildFrame(OtherUnicastMac, PeerMac, 64, fillSeed: 0x02);
        byte[] broadcast = BuildFrame(BroadcastMac, PeerMac, 64, fillSeed: 0x03);
        byte[] multicast = BuildFrame(MulticastMac, PeerMac, 64, fillSeed: 0x04);

        // 1) RCR = 0x00: akceptuje tylko własny unicast (PAR0..5)
        peerBackend.SendFrame(otherUnicast);
        peerBackend.SendFrame(broadcast);
        peerBackend.SendFrame(multicast);
        peerBackend.SendFrame(matchingUnicast);
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(1);
        nic.In((ushort)(BasePort + RegRsr)).Should().Be(RsrPrx);

        // 2) RCR = AB (0x04): akceptuje broadcast (RSR ma PHY)
        nic.Out((ushort)(BasePort + RegRcr), RcrAb);
        peerBackend.SendFrame(multicast);
        peerBackend.SendFrame(broadcast);
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(2);
        nic.In((ushort)(BasePort + RegRsr)).Should().Be((byte)(RsrPrx | RsrPhy));

        // 3) RCR = AM (0x08): odrzuca multicast gdy MAR = 0 lub inny bit, akceptuje gdy ustawiony bit hasha CRC32
        int hashIdx = ComputeMulticastHash(MulticastMac);
        int wrongHashIdx = (hashIdx + 1) & 63;
        byte[] wrongMar = new byte[8];
        wrongMar[wrongHashIdx >> 3] = (byte)(1 << (wrongHashIdx & 7));
        WriteMarPage1(nic, wrongMar);
        nic.Out((ushort)(BasePort + RegRcr), RcrAm);
        peerBackend.SendFrame(multicast);
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(2);

        byte[] matchingMar = new byte[8];
        matchingMar[hashIdx >> 3] = (byte)(1 << (hashIdx & 7));
        WriteMarPage1(nic, matchingMar);
        peerBackend.SendFrame(multicast);
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(3);
        nic.In((ushort)(BasePort + RegRsr)).Should().Be((byte)(RsrPrx | RsrPhy));

        // 4) RCR = PRO (0x10): przyjmuje dowolny unicast, broadcast i multicast
        WriteMarPage1(nic, new byte[8]);
        nic.Out((ushort)(BasePort + RegRcr), RcrPro);
        peerBackend.SendFrame(otherUnicast);
        peerBackend.SendFrame(broadcast);
        peerBackend.SendFrame(multicast);
        nic.Advance(1000);
        nic.Stats.RxPackets.Should().Be(6);

        // 5) RCR = MON | PRO: nie zapisuje do pierścienia ani nie zwiększa RxPackets
        byte currBeforeMon = ReadCurrPage1(nic);
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegRcr), RcrMon | RcrPro);
        peerBackend.SendFrame(matchingUnicast);
        peerBackend.SendFrame(broadcast);
        nic.Advance(1000);

        ReadCurrPage1(nic).Should().Be(currBeforeMon);
        (nic.In((ushort)(BasePort + RegIsr)) & IsrPrx).Should().Be(0);
        nic.Stats.RxPackets.Should().Be(6);
    }

    [Fact]
    public void IrqTracking_ShouldRaiseOnTransitionAndClearOnIsrWrite1ToClearOrImrMask()
    {
        // Arrange
        var hub = new VirtualEthernetHub("irq-hub");
        using var nicBackend = hub.Connect("nic");
        using var peerBackend = hub.Connect("peer");
        int raiseCount = 0;
        int clearCount = 0;
        using var nic = CreateNic(nicBackend, raiseIrq: () => raiseCount++, clearIrq: () => clearCount++);

        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: 0x46, curr: 0x47, rcr: 0x00, par: LocalMac, imr: 0x00);
        byte[] txFrame = BuildFrame(PeerMac, LocalMac, 64);
        byte[] rxFrame = BuildFrame(LocalMac, PeerMac, 64);

        // Act & Assert 1: ISR.PTX przy IMR = 0 nie podnosi IRQ.
        WriteRemoteDma8(nic, 0x4000, txFrame);
        nic.Out((ushort)(BasePort + RegIsr), 0xFF);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegTbcr0), 64);
        nic.Out((ushort)(BasePort + RegTbcr1), 0);
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta | CrTxp);
        raiseCount.Should().Be(0);
        clearCount.Should().Be(0);

        // Act & Assert 2: Odmaskowanie IMR przy aktywnym ISR.PTX wywołuje raiseIrq raz.
        nic.Out((ushort)(BasePort + RegImr), IsrPrx | IsrPtx);
        raiseCount.Should().Be(1);
        clearCount.Should().Be(0);

        // Act & Assert 3: Kolejne zdarzenie (PRX) gdy IRQ już aktywne nie duplikuje raiseIrq.
        peerBackend.SendFrame(rxFrame);
        nic.Advance(1000);
        raiseCount.Should().Be(1);

        // Act & Assert 4: Wyczyszczenie tylko PTX zostawia PRX aktywne -> brak clearIrq.
        nic.Out((ushort)(BasePort + RegIsr), IsrPtx);
        clearCount.Should().Be(0);

        // Act & Assert 5: Wyczyszczenie PRX (W1C) zeruje (ISR & IMR) -> wywołuje clearIrq.
        nic.Out((ushort)(BasePort + RegIsr), IsrPrx);
        clearCount.Should().Be(1);

        // Act & Assert 6: Ponowny TX podnosi IRQ, a zamaskowanie IMR = 0 zdejmuje IRQ.
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta | CrTxp);
        raiseCount.Should().Be(2);
        nic.Out((ushort)(BasePort + RegImr), 0x00);
        clearCount.Should().Be(2);

        // Act & Assert 7: Odmaskowanie IMR ponownie podnosi IRQ, bo ISR.PTX wciąż jest ustawione.
        nic.Out((ushort)(BasePort + RegImr), IsrPtx);
        raiseCount.Should().Be(3);
    }

    [Theory]
    [InlineData("52:54:00:12:34:56", new byte[] { 0x52, 0x54, 0x00, 0x12, 0x34, 0x56 })]
    [InlineData("52-54-00-12-34-56", new byte[] { 0x52, 0x54, 0x00, 0x12, 0x34, 0x56 })]
    [InlineData("aa:bb:cc:dd:ee:ff", new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF })]
    [InlineData("AA-BB-CC-DD-EE-FF", new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF })]
    [InlineData(" 01:23:45:67:89:ab ", new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB })]
    public void TryParseMacAddress_ShouldReturnTrueAndParsedBytes_WhenFormatIsValid(string input, byte[] expected)
    {
        // Act
        bool result = Ne2000.TryParseMacAddress(input, out byte[] mac);

        // Assert
        result.Should().BeTrue();
        mac.Should().Equal(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("52:54-00:12:34:56")]
    [InlineData("52:54:00:12:34")]
    [InlineData("52:54:00:12:34:56:78")]
    [InlineData("52:54:00:12:34:GG")]
    [InlineData("52.54.00.12.34.56")]
    [InlineData("525400123456")]
    public void TryParseMacAddress_ShouldReturnFalseAndEmptyArray_WhenFormatIsInvalid(string? input)
    {
        // Act
        bool result = Ne2000.TryParseMacAddress(input, out byte[] mac);

        // Assert
        result.Should().BeFalse();
        mac.Should().BeEmpty();
    }

    [Fact]
    public void Advance_ShouldAllocateZeroBytes_WhenIdleAfterWarmup()
    {
        // Arrange
        var hub = new VirtualEthernetHub("alloc-hub");
        using var backend = hub.Connect("nic");
        using var nic = CreateNic(backend);
        ConfigureRxRing(nic, pstart: 0x46, pstop: 0x80, bnry: 0x46, curr: 0x47, rcr: 0x00, par: LocalMac);

        for (int i = 0; i < 16; i++)
            nic.Advance(1000);

        // Act
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            nic.Advance(1000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

        // Assert
        allocated.Should().Be(0);
    }

    private static Ne2000 CreateNic(
        INetworkBackend? backend = null,
        Action? raiseIrq = null,
        Action? clearIrq = null) =>
        new(
            backend ?? NullNetworkBackend.Instance,
            raiseIrq: raiseIrq,
            clearIrq: clearIrq,
            basePort: BasePort,
            irq: 12,
            macAddress: LocalMac);

    private static void ConfigureSampleRegisters(Ne2000 nic)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegPstart), 0x46);
        nic.Out((ushort)(BasePort + RegPstop), 0x80);
        nic.Out((ushort)(BasePort + RegBnry), 0x46);
        nic.Out((ushort)(BasePort + RegTpsr), 0x40);
        nic.Out((ushort)(BasePort + RegRcr), 0x04);
        nic.Out((ushort)(BasePort + RegTcr), 0x02);
        nic.Out((ushort)(BasePort + RegDcr), 0x49);
        nic.Out((ushort)(BasePort + RegImr), 0x0F);

        nic.Out((ushort)(BasePort + RegCr), CrPage1 | CrRdAbort | CrSta);
        for (int i = 0; i < 6; i++)
            nic.Out((ushort)(BasePort + Page1Par0 + i), LocalMac[i]);
        nic.Out((ushort)(BasePort + Page1Curr), 0x47);
        for (int i = 0; i < 8; i++)
            nic.Out((ushort)(BasePort + Page1Mar0 + i), 0xAA);
    }

    private static void AssertDp8390ResetState(Ne2000 nic)
    {
        nic.In((ushort)(BasePort + RegCr)).Should().Be(CrRdAbort | CrStp);
        nic.In((ushort)(BasePort + RegIsr)).Should().Be(IsrRst);
        nic.In((ushort)(BasePort + RegBnry)).Should().Be(0);
        nic.In((ushort)(BasePort + RegTsr)).Should().Be(0);
        nic.In((ushort)(BasePort + RegRsr)).Should().Be(0);

        nic.Out((ushort)(BasePort + RegCr), CrPage1 | CrRdAbort | CrStp);
        for (int i = 0; i < 6; i++)
            nic.In((ushort)(BasePort + Page1Par0 + i)).Should().Be(0);
        nic.In((ushort)(BasePort + Page1Curr)).Should().Be(0);
        for (int i = 0; i < 8; i++)
            nic.In((ushort)(BasePort + Page1Mar0 + i)).Should().Be(0);

        nic.Out((ushort)(BasePort + RegCr), CrPage2 | CrRdAbort | CrStp);
        nic.In((ushort)(BasePort + RegPstart)).Should().Be(0);
        nic.In((ushort)(BasePort + RegPstop)).Should().Be(0);
        nic.In((ushort)(BasePort + RegTpsr)).Should().Be(0);
        nic.In((ushort)(BasePort + RegRcr)).Should().Be(0);
        nic.In((ushort)(BasePort + RegTcr)).Should().Be(0);
        nic.In((ushort)(BasePort + RegDcr)).Should().Be(0);
        nic.In((ushort)(BasePort + RegImr)).Should().Be(0);
    }

    private static void ConfigureRxRing(
        Ne2000 nic,
        byte pstart,
        byte pstop,
        byte bnry,
        byte curr,
        byte rcr,
        byte[] par,
        byte dcr = 0x00,
        byte imr = 0x00)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), dcr);
        nic.Out((ushort)(BasePort + RegPstart), pstart);
        nic.Out((ushort)(BasePort + RegPstop), pstop);
        nic.Out((ushort)(BasePort + RegBnry), bnry);
        nic.Out((ushort)(BasePort + RegRcr), rcr);
        nic.Out((ushort)(BasePort + RegTcr), 0x00);
        nic.Out((ushort)(BasePort + RegImr), imr);

        nic.Out((ushort)(BasePort + RegCr), CrPage1 | CrRdAbort | CrSta);
        for (int i = 0; i < 6; i++)
            nic.Out((ushort)(BasePort + Page1Par0 + i), par[i]);
        nic.Out((ushort)(BasePort + Page1Curr), curr);

        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
    }

    private static void WriteRemoteDma8(Ne2000 nic, ushort addr, ReadOnlySpan<byte> data)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), 0x00);
        nic.Out((ushort)(BasePort + RegIsr), IsrRdc);
        nic.Out((ushort)(BasePort + RegRsar0), (byte)addr);
        nic.Out((ushort)(BasePort + RegRsar1), (byte)(addr >> 8));
        nic.Out((ushort)(BasePort + RegRbcr0), (byte)data.Length);
        nic.Out((ushort)(BasePort + RegRbcr1), (byte)(data.Length >> 8));
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdWrite | CrSta);

        for (int i = 0; i < data.Length; i++)
            nic.Out((ushort)(BasePort + RegRemoteDma), data[i]);
    }

    private static byte[] ReadRemoteDma8(Ne2000 nic, ushort addr, int length)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), 0x00);
        nic.Out((ushort)(BasePort + RegIsr), IsrRdc);
        nic.Out((ushort)(BasePort + RegRsar0), (byte)addr);
        nic.Out((ushort)(BasePort + RegRsar1), (byte)(addr >> 8));
        nic.Out((ushort)(BasePort + RegRbcr0), (byte)length);
        nic.Out((ushort)(BasePort + RegRbcr1), (byte)(length >> 8));
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdRead | CrSta);

        byte[] result = new byte[length];
        for (int i = 0; i < length; i++)
            result[i] = nic.In((ushort)(BasePort + RegRemoteDma));

        return result;
    }

    private static void WriteRemoteDma16(Ne2000 nic, ushort addr, ReadOnlySpan<byte> data)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), DcrWts);
        nic.Out((ushort)(BasePort + RegIsr), IsrRdc);
        nic.Out((ushort)(BasePort + RegRsar0), (byte)addr);
        nic.Out((ushort)(BasePort + RegRsar1), (byte)(addr >> 8));
        nic.Out((ushort)(BasePort + RegRbcr0), (byte)data.Length);
        nic.Out((ushort)(BasePort + RegRbcr1), (byte)(data.Length >> 8));
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdWrite | CrSta);

        for (int i = 0; i < data.Length; i += 2)
        {
            ushort word = (ushort)(data[i] | (data[i + 1] << 8));
            nic.OutWord((ushort)(BasePort + RegRemoteDma), word);
        }
    }

    private static byte[] ReadRemoteDma16(Ne2000 nic, ushort addr, int byteLength)
    {
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdAbort | CrSta);
        nic.Out((ushort)(BasePort + RegDcr), DcrWts);
        nic.Out((ushort)(BasePort + RegIsr), IsrRdc);
        nic.Out((ushort)(BasePort + RegRsar0), (byte)addr);
        nic.Out((ushort)(BasePort + RegRsar1), (byte)(addr >> 8));
        nic.Out((ushort)(BasePort + RegRbcr0), (byte)byteLength);
        nic.Out((ushort)(BasePort + RegRbcr1), (byte)(byteLength >> 8));
        nic.Out((ushort)(BasePort + RegCr), CrPage0 | CrRdRead | CrSta);

        byte[] result = new byte[byteLength];
        for (int i = 0; i < byteLength; i += 2)
        {
            ushort word = nic.InWord((ushort)(BasePort + RegRemoteDma));
            result[i] = (byte)word;
            result[i + 1] = (byte)(word >> 8);
        }

        return result;
    }

    private static byte ReadCurrPage1(Ne2000 nic)
    {
        byte savedCr = nic.In((ushort)(BasePort + RegCr));
        nic.Out((ushort)(BasePort + RegCr), (byte)((savedCr & 0x3F) | CrPage1));
        byte curr = nic.In((ushort)(BasePort + Page1Curr));
        nic.Out((ushort)(BasePort + RegCr), savedCr);
        return curr;
    }

    private static void WriteMarPage1(Ne2000 nic, ReadOnlySpan<byte> mar)
    {
        byte savedCr = nic.In((ushort)(BasePort + RegCr));
        nic.Out((ushort)(BasePort + RegCr), (byte)((savedCr & 0x3F) | CrPage1));
        for (int i = 0; i < 8; i++)
            nic.Out((ushort)(BasePort + Page1Mar0 + i), mar[i]);
        nic.Out((ushort)(BasePort + RegCr), savedCr);
    }

    private static byte[] BuildFrame(byte[] dstMac, byte[] srcMac, int length, byte fillSeed = 0x10)
    {
        byte[] frame = new byte[length];
        dstMac.CopyTo(frame, 0);
        srcMac.CopyTo(frame, 6);
        for (int i = 12; i < length; i++)
            frame[i] = (byte)(fillSeed + (i - 12));
        return frame;
    }

    private static int ComputeMulticastHash(ReadOnlySpan<byte> mac)
    {
        uint crc = 0xFFFF_FFFF;
        for (int i = 0; i < 6; i++)
        {
            byte b = mac[i];
            for (int bit = 0; bit < 8; bit++)
            {
                bool carry = (((crc >> 31) ^ b) & 0x01) != 0;
                crc <<= 1;
                b >>= 1;
                if (carry)
                    crc ^= 0x04C1_1DB7;
            }
        }

        return (int)(crc >> 26);
    }
}
