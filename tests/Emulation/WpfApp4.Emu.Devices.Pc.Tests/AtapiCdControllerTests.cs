using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>
/// ATAPI CD-ROM controller on the secondary IDE channel. Sources: SFF-8020i (packet protocol, interrupt reason, sense data, command set),
/// ATA/ATAPI-4 (signature, SRST, IDENTIFY PACKET DEVICE), MMC-2 (READ TOC format 1, page 2Ah), SPC-2 (REQUEST SENSE, INQUIRY).
/// </summary>
public sealed class AtapiCdControllerTests
{
    private const ushort Data = 0x170, Features = 0x171, Reason = 0x172, CylLow = 0x174, CylHigh = 0x175, Head = 0x176, Command = 0x177, Alt = 0x376;
    private const byte Bsy = 0x80, Drdy = 0x40, Drq = 0x08, Err = 0x01;

    private sealed class FakeDisc(long sectors) : IOpticalImage
    {
        public bool Disposed { get; private set; }
        public long TotalSectors => sectors;
        public void ReadSector(long lba, Span<byte> destination)
        {
            for (var i = 0; i < IOpticalImage.SectorSize; i++) destination[i] = (byte)(lba * 7 + i);
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class IdentifiedDisc(string identity) : IIdentifiedOpticalImage
    {
        public long TotalSectors => 4;
        public string GetContentIdentity() => identity;
        public void ReadSector(long lba, Span<byte> destination)
        {
            for (int i = 0; i < IOpticalImage.SectorSize; i++) destination[i] = (byte)(lba * 7 + i);
        }
        public void Dispose() { }
    }

    [Fact]
    public void State_RestoresPacketAndDataInAcrossSectorBoundaries_AndRejectsOtherMedia()
    {
        var original = new AtapiCdController();
        original.SetMedia(new IdentifiedDisc("disc-a"));
        Settle(original);
        byte[] packet = Cdb(0x28, (8, 2)); // READ(10), two sectors
        original.Out(CylLow, 0x58); original.Out(CylHigh, 0x02); original.Out(Command, 0xA0);
        original.OutWord(Data, (ushort)(packet[0] | packet[1] << 8));
        var packetState = original.CaptureState();
        var copy = new AtapiCdController();
        copy.SetMedia(new IdentifiedDisc("disc-a"));
        copy.RestoreState(packetState);
        for (int i = 2; i < 12; i += 2)
        {
            ushort word = (ushort)(packet[i] | packet[i + 1] << 8);
            original.OutWord(Data, word); copy.OutWord(Data, word);
        }
        Assert.Equal(original.In(Data), copy.In(Data)); // leave the high byte pending
        var dataState = original.CaptureState();
        copy.RestoreState(dataState);
        for (int i = 0; i < 4096; i++) Assert.Equal(original.In(Data), copy.In(Data));
        Assert.Equal(original.In(Command), copy.In(Command));

        var other = new AtapiCdController();
        other.SetMedia(new IdentifiedDisc("disc-b"));
        Assert.Throws<InvalidDataException>(() => other.RestoreState(dataState));
        var unknown = new AtapiCdController();
        unknown.SetMedia(new FakeDisc(4));
        Assert.False(unknown.CanCaptureState);
        Assert.Throws<NotSupportedException>(() => unknown.CaptureState());
    }

    private static (AtapiCdController Drive, Counter Irq) Create(FakeDisc? disc = null)
    {
        var irq = new Counter();
        var drive = new AtapiCdController(irq.Hit);
        if (disc is not null) drive.SetMedia(disc);
        return (drive, irq);
    }

    private sealed class Counter { public int Count; public void Hit() => Count++; }

    private static byte[] Cdb(byte op, params (int At, byte Value)[] fields)
    {
        var cdb = new byte[12];
        cdb[0] = op;
        foreach (var (at, value) in fields) cdb[at] = value;
        return cdb;
    }

    private static void Send(AtapiCdController d, byte[] cdb, int byteLimit = 0xFFFE)
    {
        d.Out(CylLow, (byte)byteLimit);
        d.Out(CylHigh, (byte)(byteLimit >> 8));
        d.Out(Command, 0xA0);
        Assert.Equal(Drq, d.In(Command) & (Drq | Bsy));
        for (var i = 0; i < 12; i += 2) d.OutWord(Data, (ushort)(cdb[i] | (cdb[i + 1] << 8)));
    }

    /// <summary>Runs a packet and reads every DRQ block; returns the data and the number of blocks.</summary>
    private static (byte[] Data, int Blocks) Run(AtapiCdController d, byte[] cdb, int byteLimit = 0xFFFE)
    {
        Send(d, cdb, byteLimit);
        var data = new List<byte>();
        var blocks = 0;
        while ((d.In(Command) & Drq) != 0)
        {
            blocks++;
            Assert.Equal(0x02, d.In(Reason) & 0x03); // IO = 1, CoD = 0: data to the host
            var count = d.In(CylLow) | (d.In(CylHigh) << 8);
            for (var i = 0; i < count; i += 2)
            {
                var word = d.InWord(Data);
                data.Add((byte)word);
                if (i + 1 < count) data.Add((byte)(word >> 8));
            }
        }
        return ([.. data], blocks);
    }

    private static byte Sense(AtapiCdController d) => (byte)(d.In(0x171) >> 4);

    private static (byte Key, byte Asc, byte Ascq) RequestSense(AtapiCdController d)
    {
        var (data, _) = Run(d, Cdb(0x03, (4, 18)));
        return (data[2], data[12], data[13]);
    }

    private static void Settle(AtapiCdController d) // consume the unit attention of a fresh disc
    {
        Send(d, Cdb(0x00));
        _ = RequestSense(d);
    }

    [Fact]
    public void Srst_ShouldRaiseBsy_ThenLeaveTheAtapiSignature()
    {
        var (d, _) = Create();
        d.Out(CylLow, 0); d.Out(CylHigh, 0); d.Out(Reason, 0x55);

        d.Out(Alt, 0x04);
        Assert.Equal(Bsy, d.In(Alt)); // ATA/ATAPI-4 9.2: BSY as soon as SRST is set
        d.Out(Alt, 0x00);

        Assert.Equal(0, d.In(Command) & (Bsy | Drdy | Drq)); // ATAPI: DRDY stays clear after the reset
        Assert.Equal(0x14, d.In(CylLow)); Assert.Equal(0xEB, d.In(CylHigh));
        Assert.Equal(1, d.In(Reason)); Assert.Equal(1, d.In(0x173)); Assert.Equal(0x01, d.In(0x171));
    }

    [Fact]
    public void IdentifyDevice_ShouldAbortAndLeaveTheSignature_SoDriversTryPacketIdentify()
    {
        var (d, irq) = Create();
        d.Out(CylLow, 0); d.Out(CylHigh, 0); // a driver has just written zeros there
        d.Out(Command, 0xEC);

        Assert.Equal(Err, d.In(Command) & (Err | Drq));
        Assert.Equal(0x04, d.In(0x171) & 0x04); // ABRT
        Assert.Equal(0x14, d.In(CylLow)); Assert.Equal(0xEB, d.In(CylHigh)); // ATA/ATAPI-4 8.12
        Assert.Equal(1, irq.Count);
    }

    [Fact]
    public void IdentifyPacketDevice_ShouldDescribeARemovableCdRom()
    {
        var (d, _) = Create();
        d.Out(Command, 0xA1);

        var words = new ushort[256];
        Assert.NotEqual(0, d.In(Command) & Drq);
        for (var i = 0; i < 256; i++) words[i] = d.InWord(Data);

        Assert.Equal(0, d.In(Command) & Drq);
        Assert.Equal(0x8580, words[0]); // ATAPI, CD-ROM (5), removable, DRQ type 0, 12-byte packet
        var model = new StringBuilder();
        for (var i = 27; i < 47; i++) { model.Append((char)(words[i] >> 8)); model.Append((char)(words[i] & 0xFF)); } // first character in the high byte
        Assert.Equal("WPFAPP VIRTUAL CD-ROM".PadRight(40), model.ToString());
        Assert.Equal(0x0003, words[64]); // PIO 3 and 4
        Assert.Equal(0, words[63]); // no multiword DMA: not claimed because not implemented
    }

    [Fact]
    public void Packet_ShouldAbort_WhenTheDmaBitIsSet()
    {
        var (d, _) = Create();
        d.Out(Features, 0x01);
        d.Out(Command, 0xA0);

        Assert.Equal(Err, d.In(Command) & (Err | Drq));
        Assert.Equal(0x04, d.In(0x171) & 0x04);
    }

    [Fact]
    public void Packet_ShouldNotInterruptForTheCommandDrq_AndShowCommandPacketReason()
    {
        var (d, irq) = Create();
        d.Out(Command, 0xA0);

        Assert.Equal(0, irq.Count); // DRQ type 0: no INTRQ for the packet itself
        Assert.Equal(0x01, d.In(Reason) & 0x03); // CoD = 1, IO = 0
        Assert.Equal(Drq, d.In(Command) & Drq);
    }

    [Fact]
    public void Inquiry_ShouldReturnACdRomEvenWithAUnitAttentionPending()
    {
        var (d, _) = Create(new FakeDisc(10)); // SetMedia left a unit attention
        var (data, _) = Run(d, Cdb(0x12, (4, 36)));

        Assert.Equal(36, data.Length);
        Assert.Equal(0x05, data[0]); Assert.Equal(0x80, data[1]); Assert.Equal(0x21, data[3]); Assert.Equal(31, data[4]);
        Assert.Equal("WPFAPP  ", Encoding.ASCII.GetString(data, 8, 8));
        Assert.Equal("VIRTUAL CD-ROM  ", Encoding.ASCII.GetString(data, 16, 16));
        Assert.Equal(0, d.In(Command) & Err); // and the attention is still there
        Send(d, Cdb(0x00));
        Assert.Equal(Err, d.In(Command) & Err);
    }

    [Fact]
    public void TestUnitReady_WithoutADisc_ShouldReportNotReadyMediumNotPresent()
    {
        var (d, irq) = Create();
        d.Out(Alt, 0); // nIEN clear
        Settle(d); // the first command after power-on is not special without a disc change
        irq.Count = 0;
        Send(d, Cdb(0x00));

        Assert.Equal(Err, d.In(Command) & (Err | Drq));
        Assert.Equal(0x02, Sense(d)); // sense key NOT READY in bits 7-4 of the error register
        Assert.Equal(0x03, d.In(Reason) & 0x03); // CoD = 1, IO = 1: status
        Assert.Equal(1, irq.Count);
        Assert.Equal((0x02, 0x3A, 0x00), RequestSense(d));
        Assert.Equal((0, 0, 0), RequestSense(d)); // read once, cleared
    }

    [Fact]
    public void NewDisc_ShouldReportUnitAttentionOnTheFirstCommandOnly()
    {
        var (d, _) = Create(new FakeDisc(10));
        Send(d, Cdb(0x00));
        Assert.Equal(0x06, Sense(d));
        Assert.Equal((0x06, 0x28, 0x00), RequestSense(d)); // NOT READY TO READY CHANGE / MEDIUM MAY HAVE CHANGED
        Send(d, Cdb(0x00));
        Assert.Equal(0, d.In(Command) & Err);
        Assert.Equal(Drdy, d.In(Command) & (Drdy | Drq));
    }

    [Fact]
    public void RequestSense_ShouldReturnAPendingUnitAttentionAndClearIt()
    {
        var (d, _) = Create(new FakeDisc(10));
        Assert.Equal((0x06, 0x28, 0x00), RequestSense(d)); // SPC-2: REQUEST SENSE reports it (and no CHECK CONDITION first)
        Send(d, Cdb(0x00));
        Assert.Equal(0, d.In(Command) & Err);
    }

    [Fact]
    public void RequestSense_ShouldCutTheAnswerToTheAllocationLength()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        var (data, _) = Run(d, Cdb(0x03, (4, 8)));
        Assert.Equal(8, data.Length); // SFF-8020i 4.1: never more than the host asked
        Assert.Equal(0x70, data[0]);
    }

    [Fact]
    public void ReadCapacity_ShouldReturnTheLastBlockAndTheBlockSize()
    {
        var (d, _) = Create(new FakeDisc(1000));
        Settle(d);
        var (data, _) = Run(d, Cdb(0x25));

        Assert.Equal(999u, BinaryPrimitives.ReadUInt32BigEndian(data));
        Assert.Equal(2048u, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)));
    }

    [Fact]
    public void Read10_ShouldDeliverTheBlocksInDrqBlocksOfTheByteCountLimit()
    {
        var (d, irq) = Create(new FakeDisc(100));
        Settle(d);
        irq.Count = 0;
        var (data, blocks) = Run(d, Cdb(0x28, (5, 3), (8, 3)), byteLimit: 2048); // LBA 3, 3 blocks

        Assert.Equal(3 * 2048, data.Length);
        Assert.Equal(3, blocks);
        Assert.Equal(4, irq.Count); // one INTRQ per DRQ block and one for the ending status
        Assert.Equal((byte)(3 * 7), data[0]);
        Assert.Equal((byte)(5 * 7 + 5), data[2 * 2048 + 5]);
        Assert.Equal(Drdy, d.In(Command) & (Drdy | Drq | Err));
        Assert.Equal(0x03, d.In(Reason) & 0x03);
    }

    [Fact]
    public void Read10_ShouldRoundAnOddByteLimitDown_AndTreatZeroAsTheLargestEvenCount()
    {
        var (d, _) = Create(new FakeDisc(100));
        Settle(d);
        Assert.Equal(2, Run(d, Cdb(0x28, (8, 1)), byteLimit: 1025).Blocks); // 1024 + 1024
        Assert.Equal(1, Run(d, Cdb(0x28, (8, 1)), byteLimit: 0).Blocks); // 0 is invalid: whole 2048 in one block
    }

    [Fact]
    public void Read10_ShouldPublishTheBlockLengthInTheCylinderRegisters()
    {
        var (d, _) = Create(new FakeDisc(100));
        Settle(d);
        Send(d, Cdb(0x28, (8, 1)), byteLimit: 0x0300);
        Assert.Equal(0x0300, d.In(CylLow) | (d.In(CylHigh) << 8));
    }

    [Fact]
    public void Read12_ShouldUseA32BitTransferLength()
    {
        var (d, _) = Create(new FakeDisc(100));
        Settle(d);
        var (data, _) = Run(d, Cdb(0xA8, (2, 0), (5, 10), (9, 2)));
        Assert.Equal(2 * 2048, data.Length);
        Assert.Equal((byte)(10 * 7), data[0]);
    }

    [Fact]
    public void Read10_PastTheEnd_ShouldBeIllegalRequestLbaOutOfRange_AndZeroLengthIsFine()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        Send(d, Cdb(0x28, (5, 9), (8, 2)));
        Assert.Equal((0x05, 0x21, 0x00), RequestSense(d));

        Send(d, Cdb(0x28, (5, 0), (8, 0)));
        Assert.Equal(Drdy, d.In(Command) & (Drdy | Drq | Err)); // SFF-8020i 6.20: zero blocks is not an error
    }

    [Fact]
    public void ReadToc_ShouldListTrack1AndTheLeadOut_InLbaAndMsf()
    {
        var (d, _) = Create(new FakeDisc(300));
        Settle(d);
        var (lba, _) = Run(d, Cdb(0x43, (7, 0xFF), (8, 0xFF)));
        Assert.Equal(20, lba.Length);
        Assert.Equal(18, BinaryPrimitives.ReadUInt16BigEndian(lba)); // data length without itself
        Assert.Equal(1, lba[2]); Assert.Equal(1, lba[3]);
        Assert.Equal(0x14, lba[5]); Assert.Equal(1, lba[6]); Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(lba.AsSpan(8)));
        Assert.Equal(0xAA, lba[14]); Assert.Equal(300u, BinaryPrimitives.ReadUInt32BigEndian(lba.AsSpan(16)));

        var (msf, _) = Run(d, Cdb(0x43, (1, 0x02), (7, 0xFF), (8, 0xFF)));
        Assert.Equal((0, 2, 0), (msf[9], msf[10], msf[11])); // LBA 0 = 00:02:00
        Assert.Equal((0, 6, 0), (msf[17], msf[18], msf[19])); // LBA 300 + 150 = 450 = 00:06:00
    }

    [Fact]
    public void ReadToc_ShouldAnswerLeadOutAlone_AndRejectUnknownTracksAndFormats()
    {
        var (d, _) = Create(new FakeDisc(300));
        Settle(d);
        var (lead, _) = Run(d, Cdb(0x43, (6, 0xAA), (7, 0xFF), (8, 0xFF)));
        Assert.Equal(12, lead.Length);
        Assert.Equal(0xAA, lead[6]);

        Send(d, Cdb(0x43, (6, 5), (7, 0xFF), (8, 0xFF)));
        Assert.Equal((0x05, 0x24, 0x00), RequestSense(d)); // INVALID FIELD IN CDB
        Send(d, Cdb(0x43, (2, 2), (7, 0xFF), (8, 0xFF))); // full TOC (format 2): not modelled
        Assert.Equal((0x05, 0x24, 0x00), RequestSense(d));
    }

    [Fact]
    public void ReadToc_Format1_ShouldDescribeOneSession_AlsoInTheOlderByte9Form()
    {
        var (d, _) = Create(new FakeDisc(300));
        Settle(d);
        var (session, _) = Run(d, Cdb(0x43, (2, 1), (7, 0xFF), (8, 0xFF)));
        Assert.Equal(12, session.Length);
        Assert.Equal((1, 1, 1), (session[2], session[3], session[6])); // first and last session, first track of the last session
        var (older, _) = Run(d, Cdb(0x43, (7, 0xFF), (8, 0xFF), (9, 0x40))); // SFF-8020i: format in bits 7-6 of byte 9
        Assert.Equal(session, older);
    }

    [Fact]
    public void ModeSense_ShouldReportTheMediumType_AndCapabilitiesPage2A()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        var (data, _) = Run(d, Cdb(0x5A, (2, 0x2A), (8, 28)));
        Assert.Equal(28, data.Length);
        Assert.Equal(26, BinaryPrimitives.ReadUInt16BigEndian(data));
        Assert.Equal(0x01, data[2]); // 120 mm data disc
        Assert.Equal((0x2A, 0x12), (data[8], data[9]));
        Assert.Equal(0x08, data[8 + 6] & 0x08); // eject supported
        Assert.Equal(0, data[8 + 4] & 0x01); // no audio play: not claimed

        d.SetMedia(null);
        Settle(d);
        var (empty, _) = Run(d, Cdb(0x5A, (2, 0x2A), (8, 28)));
        Assert.Equal(0x70, empty[2]); // door closed, no disc
    }

    [Fact]
    public void ModeSense_ShouldRejectPagesItDoesNotHave_AndSavedValues()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        Send(d, Cdb(0x5A, (2, 0x01), (8, 28)));
        Assert.Equal((0x05, 0x24, 0x00), RequestSense(d));
        Send(d, Cdb(0x5A, (2, 0xEA), (8, 28))); // page control 3 = saved values
        Assert.Equal((0x05, 0x39, 0x00), RequestSense(d));
    }

    [Fact]
    public void ModeSelect_ShouldTakeTheParameterListAsADataOutPhaseAndComplete()
    {
        var (d, irq) = Create(new FakeDisc(10));
        Settle(d);
        irq.Count = 0;
        Send(d, Cdb(0x55, (8, 16)));
        Assert.Equal(Drq, d.In(Command) & Drq);
        Assert.Equal(0x00, d.In(Reason) & 0x03); // data to the device
        for (var i = 0; i < 8; i++) d.OutWord(Data, 0);

        Assert.Equal(0, d.In(Command) & (Drq | Err));
        Assert.Equal(0x03, d.In(Reason) & 0x03);
        Assert.Equal(2, irq.Count); // DRQ interrupt and the ending status
    }

    [Fact]
    public void PreventAllow_ShouldWorkWithoutADisc_AndBlockStartStopEject()
    {
        var disc = new FakeDisc(10);
        var (d, _) = Create(disc);
        Settle(d);
        var ejected = 0;
        d.MediaEjectedByGuest += () => ejected++;

        Send(d, Cdb(0x1E, (4, 1))); // PREVENT
        Assert.True(d.RemovalPrevented);
        Send(d, Cdb(0x1B, (4, 0x02))); // LoEj, Start = 0
        Assert.Equal((0x05, 0x53, 0x02), RequestSense(d)); // MEDIA REMOVAL PREVENTED
        Assert.True(d.HasMedia); Assert.Equal(0, ejected);

        Send(d, Cdb(0x1E, (4, 0))); // ALLOW
        Send(d, Cdb(0x1B, (4, 0x02)));
        Assert.False(d.HasMedia); Assert.Equal(1, ejected); Assert.True(disc.Disposed);
        Send(d, Cdb(0x00)); // the guest did the eject itself: plain NOT READY, no unit attention
        Assert.Equal((0x02, 0x3A, 0x00), RequestSense(d));
    }

    [Fact]
    public void Reset_ShouldClearThePreventState()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        Send(d, Cdb(0x1E, (4, 1)));
        d.Reset();
        Assert.False(d.RemovalPrevented);
    }

    [Fact]
    public void UnknownPacket_ShouldBeIllegalRequestInvalidOpcode()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        Send(d, Cdb(0x46)); // GET CONFIGURATION is not modelled
        Assert.Equal((0x05, 0x20, 0x00), RequestSense(d));
    }

    [Fact]
    public void Nien_ShouldMaskTheInterruptButNotTheStatus()
    {
        var (d, irq) = Create(new FakeDisc(10));
        Settle(d);
        d.Out(Alt, 0x02);
        irq.Count = 0;
        Send(d, Cdb(0x00));
        Assert.Equal(0, irq.Count);
        Assert.Equal(Drdy, d.In(Command) & (Drdy | Err));
    }

    [Fact]
    public void DeviceOne_ShouldNotAnswer()
    {
        var (d, _) = Create(new FakeDisc(10));
        d.Out(Head, 0xB0); // device 1
        Assert.Equal(0, d.In(Command));
        d.Out(Command, 0xA0); // ignored
        d.Out(Head, 0xA0);
        Assert.Equal(0, d.In(Command) & Drq);
    }

    [Fact]
    public void ExecuteDeviceDiagnostic_ShouldLeaveTheSignatureAndErrorCode01()
    {
        var (d, irq) = Create();
        d.Out(CylLow, 0);
        d.Out(Command, 0x90);
        Assert.Equal(0x01, d.In(0x171));
        Assert.Equal((0x14, 0xEB), (d.In(CylLow), d.In(CylHigh)));
        Assert.Equal(1, irq.Count);
    }

    [Fact]
    public void ByteWiseDataReads_ShouldDeliverTheSameBytesAsWordReads()
    {
        var (d, _) = Create(new FakeDisc(10));
        Settle(d);
        Send(d, Cdb(0x25));
        var bytes = new byte[8];
        for (var i = 0; i < 8; i++) bytes[i] = d.In(Data);
        Assert.Equal(9u, BinaryPrimitives.ReadUInt32BigEndian(bytes));
        Assert.Equal(0, d.In(Command) & Drq);
    }

    [Fact]
    public void SetMedia_ShouldDisposeTheDiscItReplaces()
    {
        var first = new FakeDisc(10);
        var (d, _) = Create(first);
        d.SetMedia(new FakeDisc(5));
        Assert.True(first.Disposed);
    }
}
