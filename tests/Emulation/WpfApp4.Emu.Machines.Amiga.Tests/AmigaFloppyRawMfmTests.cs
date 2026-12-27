using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaFloppyRawMfmTests
{
    private const uint CiaBPrb = 0xBFD100, CiaBDdrb = 0xBFD300;
    private const byte Deselected = 0xFF, Df0MotorOn = 0x77;

    [Fact]
    public void ExtendedUaeExt1SupportsMixedAmigaDosAndVariableLengthRawMfmTracks()
    {
        byte[] dosTrack0 = new byte[5632];
        for (int i = 0; i < dosTrack0.Length; i++) dosTrack0[i] = (byte)(i * 7 + 3);

        const int rawWords = 6500;
        byte[] rawTrack1 = new byte[rawWords * 2];
        for (int w = 0; w < rawWords; w++)
            BinaryPrimitives.WriteUInt16BigEndian(rawTrack1.AsSpan(w * 2, 2), (ushort)(0xA000 + (w & 0x0FFF)));
        const ushort customSync = 0x9521;
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack1.AsSpan(200 * 2, 2), customSync);
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack1.AsSpan(201 * 2, 2), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack1.AsSpan(202 * 2, 2), 0xABCD);

        byte[] ext1 = BuildUaeExt1(
            (0, (ushort)0, dosTrack0),
            (1, customSync, rawTrack1));

        AmigaMachine machine = Create();
        machine.Bus.Floppy.InsertImage(0, ext1, writeProtected: true);
        Assert.True(machine.Bus.Floppy.HasDisk(0));
        Assert.True(machine.Bus.Floppy.IsExtendedImage(0));

        // Track 0 (side 0): standard AmigaDOS track (6334 words)
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        Assert.Equal(AmigaMfm.TrackWords, machine.Bus.Floppy.CurrentTrackWords);

        // Select head 1 (/SIDE low = bit 2 cleared -> 0x73): raw MFM track (6500 words)
        Drive(machine, 0x73);
        Assert.Equal(rawWords, machine.Bus.Floppy.CurrentTrackWords);

        // IndexFlag must fire on word 6500 (scanline 3250), not on 3167.
        RunLines(machine, 3167);
        Assert.Equal(0, machine.Bus.CiaB.ReadRegister(13) & 0x10);
        RunLines(machine, (rawWords / 2) - 3167 - 1);
        Assert.Equal(0, machine.Bus.CiaB.ReadRegister(13) & 0x10);
        RunLines(machine, 1);
        Assert.Equal(0x10, machine.Bus.CiaB.ReadRegister(13) & 0x10);

        // Read with custom DSKSYNC = 0x9521 and WORDSYNC enabled
        WriteWord(machine, 0x09E, 0x8400); // WORDSYNC
        WriteWord(machine, 0x07E, customSync);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, 0x8002); WriteWord(machine, 0x024, 0x8002); // 2 words after sync

        RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 4000);
        Assert.NotEqual(0, Word(machine, 0x01E) & 0x1000); // DSKSYN
        Assert.Equal(0x1234, BinaryPrimitives.ReadUInt16BigEndian(machine.Bus.ChipRam.AsSpan(0x4000, 2)));
        Assert.Equal(0xABCD, BinaryPrimitives.ReadUInt16BigEndian(machine.Bus.ChipRam.AsSpan(0x4002, 2)));
    }

    [Fact]
    public void ExtendedUae1AdfSupportsRawBitLengthTracksAndCustomSync()
    {
        const int rawWords = 6400;
        byte[] rawTrack0 = new byte[rawWords * 2];
        Array.Fill(rawTrack0, (byte)0xAA);
        const ushort syncWord = 0x8A91;
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack0.AsSpan(50 * 2, 2), syncWord);
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack0.AsSpan(51 * 2, 2), 0xCAFE);
        BinaryPrimitives.WriteUInt16BigEndian(rawTrack0.AsSpan(52 * 2, 2), 0xBABE);

        byte[] ext2 = BuildUae1Adf(160, track =>
            track == 0 ? ((ushort)1, rawTrack0, (uint)(rawWords * 16)) : ((ushort)0, Array.Empty<byte>(), 0u));

        AmigaMachine machine = Create();
        machine.Bus.Floppy.InsertImage(0, ext2, writeProtected: true);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        Assert.Equal(rawWords, machine.Bus.Floppy.CurrentTrackWords);

        WriteWord(machine, 0x09E, 0x8400);
        WriteWord(machine, 0x07E, syncWord);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4200);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, 0x8002); WriteWord(machine, 0x024, 0x8002);

        RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 4000);
        Assert.Equal(0xCAFE, BinaryPrimitives.ReadUInt16BigEndian(machine.Bus.ChipRam.AsSpan(0x4200, 2)));
        Assert.Equal(0xBABE, BinaryPrimitives.ReadUInt16BigEndian(machine.Bus.ChipRam.AsSpan(0x4202, 2)));

        RunLines(machine, rawWords / 2);
        Assert.Equal(0x10, machine.Bus.CiaB.ReadRegister(13) & 0x10);
    }

    [Fact]
    public void WeakBitsPerturbOnlyMaskedBitsAcrossSuccessiveReads()
    {
        byte[] adf = new byte[AmigaFloppy.ImageBytes];
        for (int i = 0; i < 5632; i++) adf[i] = (byte)(i * 13 + 5);

        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, adf, writeProtected: true);

        byte[] weakMask = new byte[AmigaMfm.TrackBytes];
        // Mask words 10..15 completely and low nibble of word 16; words 0..9 and 17..19 stay deterministic.
        for (int w = 10; w <= 15; w++)
            BinaryPrimitives.WriteUInt16BigEndian(weakMask.AsSpan(w * 2, 2), 0xFFFF);
        BinaryPrimitives.WriteUInt16BigEndian(weakMask.AsSpan(16 * 2, 2), 0x000F);
        machine.Bus.Floppy.SetTrackWeakBits(0, 0, weakMask);

        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);

        ushort[] firstRead = ReadWordsFromHead(machine, 0x4000, 20);
        // Spin remainder of revolution back to word 0
        RunLines(machine, (AmigaMfm.TrackWords - 20) / 2);
        ushort[] secondRead = ReadWordsFromHead(machine, 0x4100, 20);

        for (int w = 0; w < 10; w++) Assert.Equal(firstRead[w], secondRead[w]);
        for (int w = 17; w < 20; w++) Assert.Equal(firstRead[w], secondRead[w]);
        Assert.Equal(firstRead[16] & 0xFFF0, secondRead[16] & 0xFFF0);
        bool anyWeakChanged = false;
        for (int w = 10; w <= 15; w++)
            if (firstRead[w] != secondRead[w]) anyWeakChanged = true;
        Assert.True(anyWeakChanged, "Masked weak-bit words should vary across consecutive track reads.");

        // Clearing weak bits restores deterministic reads.
        machine.Bus.Floppy.SetTrackWeakBits(0, 0, null);
        RunLines(machine, (AmigaMfm.TrackWords - 20) / 2);
        ushort[] clean1 = ReadWordsFromHead(machine, 0x4200, 20);
        RunLines(machine, (AmigaMfm.TrackWords - 20) / 2);
        ushort[] clean2 = ReadWordsFromHead(machine, 0x4300, 20);
        Assert.Equal(clean1, clean2);
    }

    [Fact]
    public void ScanlineTickWithExtendedTrackAndWeakBitsAllocatesZeroBytes()
    {
        byte[] raw = new byte[6450 * 2];
        Array.Fill(raw, (byte)0x55);
        byte[] ext2 = BuildUae1Adf(160, t => t == 0 ? ((ushort)1, raw, (uint)(6450 * 16)) : ((ushort)0, Array.Empty<byte>(), 0u));

        AmigaMachine machine = Create();
        AmigaFloppy floppy = machine.Bus.Floppy;
        floppy.InsertImage(0, ext2, writeProtected: true);
        byte[] weakMask = new byte[6450 * 2];
        weakMask[100] = 0xFF;
        floppy.SetTrackWeakBits(0, 0, weakMask);
        floppy.SetDriveControl(Deselected);
        floppy.SetDriveControl(Df0MotorOn);

        for (int warm = 0; warm < 100; warm++) floppy.ScanlineTick(0x8210, 0);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int line = 0; line < 4000; line++) floppy.ScanlineTick(0x8210, 0);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    [Fact]
    public void DmsDecoderUnpacksStoreMode0ToExactAdf()
    {
        byte[] expected = new byte[AmigaFloppy.ImageBytes];
        byte[] cyl0 = PatternCylinder(0x11);
        byte[] cyl79 = PatternCylinder(0x79);
        cyl0.CopyTo(expected, 0);
        cyl79.CopyTo(expected, 79 * AmigaDmsDecoder.CylinderBytes);

        byte[] dms = BuildDms(
            (0xFFFF, 0, (ushort)5, (ushort)5, (byte[])[(byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O']), // banner track skipped
            (0, 0, (ushort)cyl0.Length, (ushort)cyl0.Length, cyl0),
            (79, 0, (ushort)cyl79.Length, (ushort)cyl79.Length, cyl79));

        Assert.True(AmigaDmsDecoder.IsDms(dms));
        byte[] decoded = AmigaDmsDecoder.DecodeToAdf(dms);
        Assert.Equal(expected, decoded);
    }

    [Fact]
    public void DmsDecoderUnpacksRleMode1IncludingEscapedMarkerAndExtendedRuns()
    {
        byte[] cyl0 = new byte[AmigaDmsDecoder.CylinderBytes];
        cyl0[0] = 0x90; // literal 0x90
        Array.Fill(cyl0, (byte)0x42, 1, 10);
        Array.Fill(cyl0, (byte)0xA5, 11, 500); // > 254 run uses 0x90 0xFF <val> <len_hi> <len_lo>
        for (int i = 511; i < cyl0.Length; i++) cyl0[i] = (byte)(i & 0x7F);

        using MemoryStream packed = new();
        packed.WriteByte(0x90); packed.WriteByte(0x00); // literal 0x90
        packed.WriteByte(0x90); packed.WriteByte(10); packed.WriteByte(0x42);
        packed.WriteByte(0x90); packed.WriteByte(0xFF); packed.WriteByte(0xA5); packed.WriteByte(0x01); packed.WriteByte(0xF4); // 500
        for (int i = 511; i < cyl0.Length; i++) packed.WriteByte(cyl0[i]);

        byte[] dms = BuildDms((0, 1, (ushort)cyl0.Length, (ushort)cyl0.Length, packed.ToArray(), cyl0));
        byte[] decoded = AmigaDmsDecoder.DecodeToAdf(dms);
        Assert.Equal(cyl0, decoded.AsSpan(0, AmigaDmsDecoder.CylinderBytes).ToArray());
    }

    [Fact]
    public void DmsDecoderUnpacksQuickMode2AndMountsIntoAmigaFloppy()
    {
        byte[] cyl0 = new byte[AmigaDmsDecoder.CylinderBytes];
        byte[] pattern = [0xDE, 0xAD, 0xBE, 0xEF];
        for (int i = 0; i < cyl0.Length; i++) cyl0[i] = pattern[i & 3];

        byte[] packed = EncodeQuickNoMatches(cyl0);
        byte[] dms = BuildDms((0, 2, (ushort)cyl0.Length, (ushort)cyl0.Length, packed, cyl0));

        byte[] decoded = AmigaDmsDecoder.DecodeToAdf(dms);
        Assert.Equal(cyl0, decoded.AsSpan(0, AmigaDmsDecoder.CylinderBytes).ToArray());

        // Also test a real QUICK back-reference match: literal A, B, C, D then match len=4 at offset=3.
        byte[] matchCyl = new byte[AmigaDmsDecoder.CylinderBytes];
        matchCyl[0] = 0x12; matchCyl[1] = 0x34; matchCyl[2] = 0x56; matchCyl[3] = 0x78;
        matchCyl[4] = 0x12; matchCyl[5] = 0x34; matchCyl[6] = 0x56; matchCyl[7] = 0x78;
        BitWriter bw = new();
        for (int i = 0; i < 4; i++) { bw.WriteBits(1, 1); bw.WriteBits(matchCyl[i], 8); }
        bw.WriteBits(0, 1); // match
        bw.WriteBits(2, 2); // len = 2 + 2 = 4
        bw.WriteBits(3, 8); // offset = 3 -> quick_text_loc - 3 - 1 = start of 0x12
        for (int i = 8; i < matchCyl.Length; i++) { bw.WriteBits(1, 1); bw.WriteBits(0, 8); }
        byte[] matchPacked = bw.ToArray();
        byte[] matchDms = BuildDms((0, 2, (ushort)matchCyl.Length, (ushort)matchCyl.Length, matchPacked, matchCyl));

        AmigaMachine machine = Create();
        machine.Bus.Floppy.InsertImage(0, matchDms, writeProtected: true);
        Assert.True(machine.Bus.Floppy.HasDisk(0));
        Assert.Equal(matchCyl, machine.Bus.Floppy.Image(0)!.AsSpan(0, AmigaDmsDecoder.CylinderBytes).ToArray());
    }

    [Fact]
    public void DmsDecoderUnpacksMediumMode3()
    {
        byte[] cyl0 = new byte[AmigaDmsDecoder.CylinderBytes];
        cyl0[0] = 0xAA; cyl0[1] = 0xBB; cyl0[2] = 0xCC;
        cyl0[3] = 0xAA; cyl0[4] = 0xBB; cyl0[5] = 0xCC;

        BitWriter bw = new();
        // 3 literals
        for (int i = 0; i < 3; i++) { bw.WriteBits(1, 1); bw.WriteBits(cyl0[i], 8); }
        // Match: len = 3 (d_code 0 => 3-bit code 000), dist = 2 (d_code 0 => 3-bit code 000 + 8-bit 2)
        bw.WriteBits(0, 1);
        bw.WriteBits(0, 3); // d_code = 0 -> len = 0 + 3 = 3
        bw.WriteBits(0, 3); // d_code = 0 -> upper 6 bits = 0
        bw.WriteBits(2, 8); // lower 8 bits = 2 -> dist = 2 (src = loc - 2 - 1)
        for (int i = 6; i < cyl0.Length; i++) { bw.WriteBits(1, 1); bw.WriteBits(0, 8); }

        byte[] dms = BuildDms((0, 3, (ushort)cyl0.Length, (ushort)cyl0.Length, bw.ToArray(), cyl0));
        byte[] decoded = AmigaDmsDecoder.DecodeToAdf(dms);
        Assert.Equal(cyl0, decoded.AsSpan(0, AmigaDmsDecoder.CylinderBytes).ToArray());
    }

    [Fact]
    public void DmsDecoderRejectsInvalidTruncatedAndUnsupportedArchives()
    {
        Assert.False(AmigaDmsDecoder.IsDms("ADF!"u8));
        Assert.Throws<InvalidDataException>(() => AmigaDmsDecoder.DecodeToAdf("ADF!"u8));

        byte[] cyl0 = PatternCylinder(0x33);
        byte[] valid = BuildDms((0, 0, (ushort)cyl0.Length, (ushort)cyl0.Length, cyl0));

        // Truncated
        Assert.Throws<InvalidDataException>(() => AmigaDmsDecoder.DecodeToAdf(valid.AsSpan(0, valid.Length - 10)));

        // Corrupt header CRC
        byte[] badHeaderCrc = (byte[])valid.Clone();
        badHeaderCrc[54] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => AmigaDmsDecoder.DecodeToAdf(badHeaderCrc));

        // Corrupt data CRC
        byte[] badDataCrc = (byte[])valid.Clone();
        badDataCrc[^1] ^= 0x01;
        Assert.Throws<InvalidDataException>(() => AmigaDmsDecoder.DecodeToAdf(badDataCrc));

        // Heavy1 (mode 5) throws NotSupportedException with mode name
        byte[] heavy1 = BuildDms((0, 5, (ushort)cyl0.Length, (ushort)cyl0.Length, cyl0));
        NotSupportedException ex = Assert.Throws<NotSupportedException>(() => AmigaDmsDecoder.DecodeToAdf(heavy1));
        Assert.Contains("HEAVY1", ex.Message);

        // Encrypted DMS throws NotSupportedException
        byte[] encrypted = (byte[])valid.Clone();
        encrypted[11] |= 0x02;
        BinaryPrimitives.WriteUInt16BigEndian(encrypted.AsSpan(54, 2), AmigaDmsDecoder.Crc16(encrypted.AsSpan(4, 50)));
        Assert.Throws<NotSupportedException>(() => AmigaDmsDecoder.DecodeToAdf(encrypted));
    }

    [Fact]
    public void RestoreWithDeselectedExtendedAdfAndUnstartedWriteSucceeds()
    {
        const int rawWords = 6500;
        byte[] rawTrack0 = new byte[rawWords * 2];
        Array.Fill(rawTrack0, (byte)0xAA);
        byte[] ext1 = BuildUaeExt1((0, (ushort)0x4489, rawTrack0));

        AmigaMachine machine = Create();
        machine.Bus.Floppy.InsertImage(0, ext1, writeProtected: true);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        RunLines(machine, 3200); // position = 6400 > AmigaMfm.TrackWords
        Drive(machine, Deselected);

        AmigaFloppySnapshot snap = machine.Bus.Floppy.Capture();
        Assert.Equal(0xFF, snap.Control);
        Assert.Equal(6400, snap.Position);
        Assert.False(snap.WriteStarted);

        AmigaMachine restored = Create();
        restored.Bus.Floppy.InsertImage(0, ext1, writeProtected: true);
        restored.Bus.Floppy.Restore(snap);
        Assert.Equal(6400, restored.Bus.Floppy.Capture().Position);

        // WriteStart is ignored when WriteStarted is false, and validated when WriteStarted is true.
        restored.Bus.Floppy.Restore(snap with { WriteStarted = false, WriteStart = 99999 });
        Assert.Throws<ArgumentException>(() => restored.Bus.Floppy.Restore(snap with { WriteStarted = true, WriteStart = 99999 }));
    }

    [Fact]
    public void DmsDecoderRespectsTrackResetFlag()
    {
        byte[] cyl0 = new byte[AmigaDmsDecoder.CylinderBytes];
        Array.Fill(cyl0, (byte)0x41);
        byte[] packed0 = EncodeQuickNoMatches(cyl0);

        // Track 1 starts with a 4-byte QUICK match at offset=0 (quickLoc - 0 - 1 = 250).
        // With flags=0 (reset), text[250..253] is 0x00; with flags=1 (keep), text[250..253] is 0x41 from track 0.
        BitWriter bw = new();
        bw.WriteBits(0, 1); // match
        bw.WriteBits(2, 2); // len = 4
        bw.WriteBits(0, 8); // offset = 0
        for (int i = 4; i < AmigaDmsDecoder.CylinderBytes; i++) { bw.WriteBits(1, 1); bw.WriteBits(0x22, 8); }
        byte[] packed1 = bw.ToArray();

        byte[] expectedReset = new byte[AmigaDmsDecoder.CylinderBytes];
        Array.Fill(expectedReset, (byte)0x22, 4, AmigaDmsDecoder.CylinderBytes - 4);
        byte[] dmsReset = BuildDmsWithFlags(
            (0, 0, 2, (ushort)cyl0.Length, (ushort)cyl0.Length, packed0, cyl0),
            (1, 0, 2, (ushort)expectedReset.Length, (ushort)expectedReset.Length, packed1, expectedReset));
        byte[] decodedReset = AmigaDmsDecoder.DecodeToAdf(dmsReset);
        Assert.Equal(expectedReset, decodedReset.AsSpan(AmigaDmsDecoder.CylinderBytes, AmigaDmsDecoder.CylinderBytes).ToArray());

        byte[] expectedKeep = new byte[AmigaDmsDecoder.CylinderBytes];
        Array.Fill(expectedKeep, (byte)0x41, 0, 4);
        Array.Fill(expectedKeep, (byte)0x22, 4, AmigaDmsDecoder.CylinderBytes - 4);
        byte[] dmsKeep = BuildDmsWithFlags(
            (0, 0, 2, (ushort)cyl0.Length, (ushort)cyl0.Length, packed0, cyl0),
            (1, 1, 2, (ushort)expectedKeep.Length, (ushort)expectedKeep.Length, packed1, expectedKeep));
        byte[] decodedKeep = AmigaDmsDecoder.DecodeToAdf(dmsKeep);
        Assert.Equal(expectedKeep, decodedKeep.AsSpan(AmigaDmsDecoder.CylinderBytes, AmigaDmsDecoder.CylinderBytes).ToArray());
    }

    [Fact]
    public void ParseExt2RejectsTrackBitsUintOverflow()
    {
        byte[] ext2 = BuildUae1Adf(1, _ => ((ushort)1, new byte[4], 0xFFFF_FFF8u));
        AmigaMachine machine = Create();
        Assert.Throws<InvalidDataException>(() => machine.Bus.Floppy.InsertImage(0, ext2, writeProtected: true));
    }

    private static ushort[] ReadWordsFromHead(AmigaMachine machine, uint chipAddress, int wordCount)
    {
        WriteWord(machine, 0x09E, 0x0400); // clear WORDSYNC
        WriteWord(machine, 0x020, (ushort)(chipAddress >> 16));
        WriteWord(machine, 0x022, (ushort)chipAddress);
        WriteWord(machine, 0x096, 0x8210);
        ushort dsklen = (ushort)(0x8000 | wordCount);
        WriteWord(machine, 0x024, dsklen);
        WriteWord(machine, 0x024, dsklen);
        RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 100);
        WriteWord(machine, 0x09C, 0x0002); // clear DSKBLK

        ushort[] result = new ushort[wordCount];
        for (int i = 0; i < wordCount; i++)
            result[i] = BinaryPrimitives.ReadUInt16BigEndian(machine.Bus.ChipRam.AsSpan((int)chipAddress + i * 2, 2));
        return result;
    }

    private static byte[] BuildUaeExt1(params (int Track, ushort Sync, byte[] Data)[] overrides)
    {
        var map = overrides.ToDictionary(x => x.Track);
        using MemoryStream ms = new();
        ms.Write("UAE--ADF"u8);
        byte[] table = new byte[160 * 4];
        for (int t = 0; t < 160; t++)
        {
            if (map.TryGetValue(t, out var entry))
            {
                BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(t * 4, 2), entry.Sync);
                BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(t * 4 + 2, 2), (ushort)entry.Data.Length);
            }
        }
        ms.Write(table);
        for (int t = 0; t < 160; t++)
            if (map.TryGetValue(t, out var entry)) ms.Write(entry.Data);
        return ms.ToArray();
    }

    private static byte[] BuildUae1Adf(int trackCount, Func<int, (ushort Type, byte[] Data, uint Bits)> trackFactory)
    {
        using MemoryStream ms = new();
        ms.Write("UAE-1ADF"u8);
        Span<byte> hdr = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(hdr[..2], 0);
        BinaryPrimitives.WriteUInt16BigEndian(hdr[2..4], (ushort)trackCount);
        ms.Write(hdr);

        var payloads = new byte[trackCount][];
        byte[] entry = new byte[12];
        for (int i = 0; i < trackCount; i++)
        {
            var (type, data, bits) = trackFactory(i);
            payloads[i] = data;
            Array.Clear(entry);
            BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(2, 2), type);
            BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(4, 4), (uint)data.Length);
            BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(8, 4), bits);
            ms.Write(entry);
        }
        for (int i = 0; i < trackCount; i++) ms.Write(payloads[i]);
        return ms.ToArray();
    }

    private static byte[] BuildDmsWithFlags(params (ushort Track, byte Flags, byte Mode, ushort RleLen, ushort UnpkLen, byte[] Packed, byte[]? Unpacked)[] tracks)
    {
        using MemoryStream ms = new();
        byte[] fileHdr = new byte[AmigaDmsDecoder.FileHeaderBytes];
        "DMS!"u8.CopyTo(fileHdr);
        BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(18, 2), 79);
        BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(42, 2), 1); // DD
        BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(54, 2), AmigaDmsDecoder.Crc16(fileHdr.AsSpan(4, 50)));
        ms.Write(fileHdr);

        byte[] trkHdr = new byte[AmigaDmsDecoder.TrackHeaderBytes];
        foreach (var t in tracks)
        {
            Array.Clear(trkHdr);
            trkHdr[0] = (byte)'T'; trkHdr[1] = (byte)'R';
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(2, 2), t.Track);
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(6, 2), (ushort)t.Packed.Length);
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(8, 2), t.RleLen);
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(10, 2), t.UnpkLen);
            trkHdr[12] = t.Flags;
            trkHdr[13] = t.Mode;
            byte[] rawForSum = t.Unpacked ?? t.Packed;
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(14, 2), AmigaDmsDecoder.Checksum16(rawForSum));
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(16, 2), AmigaDmsDecoder.Crc16(t.Packed));
            BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(18, 2), AmigaDmsDecoder.Crc16(trkHdr.AsSpan(0, 18)));
            ms.Write(trkHdr);
            ms.Write(t.Packed);
        }
        return ms.ToArray();
    }

    private static byte[] BuildDms(params (ushort Track, byte Mode, ushort RleLen, ushort UnpkLen, byte[] Packed, byte[]? Unpacked)[] tracks) =>
        BuildDmsWithFlags(tracks.Select(t => (t.Track, (byte)0, t.Mode, t.RleLen, t.UnpkLen, t.Packed, t.Unpacked)).ToArray());

    private static byte[] BuildDms(params (ushort Track, byte Mode, ushort RleLen, ushort UnpkLen, byte[] Data)[] tracks) =>
        BuildDms(tracks.Select(t => (t.Track, t.Mode, t.RleLen, t.UnpkLen, t.Data, (byte[]?)t.Data)).ToArray());

    private static byte[] EncodeQuickNoMatches(byte[] data)
    {
        BitWriter bw = new();
        for (int i = 0; i < data.Length; i++)
        {
            bw.WriteBits(1, 1);
            bw.WriteBits(data[i], 8);
        }
        return bw.ToArray();
    }

    private static byte[] PatternCylinder(byte seed)
    {
        byte[] data = new byte[AmigaDmsDecoder.CylinderBytes];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(seed + i * 19);
        return data;
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private byte _cur;
        private int _bits;

        public void WriteBits(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                _cur = (byte)((_cur << 1) | ((value >> i) & 1));
                if (++_bits == 8)
                {
                    _bytes.Add(_cur);
                    _cur = 0;
                    _bits = 0;
                }
            }
        }

        public byte[] ToArray()
        {
            if (_bits > 0) _bytes.Add((byte)(_cur << (8 - _bits)));
            return [.. _bytes];
        }
    }

    private static AmigaMachine Create()
    {
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], new byte[256 * 1024]);
        Drive(machine, Deselected);
        machine.Bus.WriteByte(CiaBDdrb, 0xFF, M68kFunctionCode.SupervisorData);
        return machine;
    }

    private static void Drive(AmigaMachine machine, byte control) =>
        machine.Bus.WriteByte(CiaBPrb, control, M68kFunctionCode.SupervisorData);

    private static int Word(AmigaMachine machine, uint register) =>
        machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + register, M68kFunctionCode.SupervisorData);

    private static void WriteWord(AmigaMachine machine, uint register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static void RunLines(AmigaMachine machine, int lines)
    {
        for (int line = 0; line < lines; line++) machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
    }

    private static void RunUntil(AmigaMachine machine, Func<bool> done, int maxLines)
    {
        for (int line = 0; line < maxLines && !done(); line++) machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.True(done(), "The condition did not occur within the line limit.");
    }
}
