using System.Buffers.Binary;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaScpDecoderTests
{
    [Fact]
    public void IsScpChecksMagicAndHeaderLength()
    {
        Assert.False(AmigaScpDecoder.IsScp("SCP"u8));
        byte[] header = new byte[AmigaScpDecoder.FileHeaderBytes];
        "SCP"u8.CopyTo(header);
        Assert.True(AmigaScpDecoder.IsScp(header));
        header[0] = (byte)'X';
        Assert.False(AmigaScpDecoder.IsScp(header));
    }

    [Fact]
    public void DecodeToExtendedAdfRoundTripsSyntheticAmigaDosTrack()
    {
        byte[] sectors = new byte[AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes];
        for (int i = 0; i < sectors.Length; i++)
            sectors[i] = (byte)((i * 37 + 13) & 0xFF);

        byte[] mfmTrack = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrackSectors(sectors, trackIndex: 0, mfmTrack);

        // Build SCP with a small leading bit offset so sync alignment is exercised too.
        byte[] scp = BuildScpImage(
            startTrack: 0,
            endTrack: 0,
            flags: 0x01,
            revolutions: 1,
            trackFluxWords: new Dictionary<int, ushort[]> { [0] = EncodeMfmToFluxWords(mfmTrack, cellTicks: 80, leadingZeros: 5) });

        byte[] ext2 = AmigaScpDecoder.DecodeToExtendedAdf(scp);
        Assert.True(AmigaFloppy.IsExtendedAdf(ext2));

        AmigaFloppy floppy = new();
        floppy.InsertImage(0, scp, writeProtected: false);
        Assert.True(floppy.HasDisk(0));
        Assert.True(floppy.IsExtendedImage(0));
        Assert.True(floppy.IsWriteProtected(0));

        // Verify the decoded MFM track recovers every sector byte-for-byte via AmigaMfm.
        byte[] decodedTrack = ExtractExt2Track(ext2, 0);
        byte[] recoveredImage = new byte[AmigaFloppy.ImageBytes];
        int validSectors = AmigaMfm.DecodeTrack(decodedTrack, recoveredImage, trackIndex: 0);
        Assert.Equal(AmigaMfm.SectorsPerTrack, validSectors);
        Assert.Equal(sectors, recoveredImage.AsSpan(0, sectors.Length).ToArray());
    }

    [Fact]
    public void DecodeToExtendedAdfHandlesZeroOverflowAnd360RpmFlag()
    {
        byte[] sectors = new byte[AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes];
        for (int i = 0; i < sectors.Length; i++)
            sectors[i] = (byte)(i ^ 0x5A);

        byte[] mfmTrack = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrackSectors(sectors, trackIndex: 2, mfmTrack);

        // At 360 RPM nominal bitcell is 80 * 300 / 360 = 66.67 ticks.
        ushort[] flux = EncodeMfmToFluxWords(mfmTrack, cellTicks: 67, leadingZeros: 0);
        // Prepend a long gap encoded with a 0x0000 overflow marker (65536 + 1000 ticks).
        ushort[] withOverflow = new ushort[flux.Length + 2];
        withOverflow[0] = 0x0000;
        withOverflow[1] = 1000;
        Array.Copy(flux, 0, withOverflow, 2, flux.Length);

        byte[] scp = BuildScpImage(
            startTrack: 2,
            endTrack: 2,
            flags: 0x05, // index-cued + 360 RPM
            revolutions: 1,
            trackFluxWords: new Dictionary<int, ushort[]> { [2] = withOverflow });

        byte[] ext2 = AmigaScpDecoder.DecodeToExtendedAdf(scp);
        byte[] decodedTrack = ExtractExt2Track(ext2, 2);

        // Align view to the first sector sync word (AmigaMfm.DecodeTrack only scans 6334 words,
        // whereas AmigaFloppy rotates across the full raw track length and gates on WORDSYNC).
        int syncByte = FindSyncOffset(decodedTrack);
        Assert.True(syncByte >= 0);
        byte[] alignedTrack = new byte[AmigaMfm.TrackBytes];
        int copyLen = Math.Min(alignedTrack.Length, decodedTrack.Length - syncByte);
        decodedTrack.AsSpan(syncByte, copyLen).CopyTo(alignedTrack);

        byte[] recoveredImage = new byte[AmigaFloppy.ImageBytes];
        int validSectors = AmigaMfm.DecodeTrack(alignedTrack, recoveredImage, trackIndex: 2);
        Assert.Equal(AmigaMfm.SectorsPerTrack, validSectors);
        Assert.Equal(sectors, recoveredImage.AsSpan(2 * sectors.Length, sectors.Length).ToArray());
    }

    private static int FindSyncOffset(byte[] track)
    {
        for (int i = 0; i + 3 < track.Length; i += 2)
        {
            if (track[i] == 0x44 && track[i + 1] == 0x89 && track[i + 2] == 0x44 && track[i + 3] == 0x89)
                return i;
        }
        return -1;
    }

    [Fact]
    public void DecodeToExtendedAdfRejectsInvalidHeaders()
    {
        Assert.Throws<InvalidDataException>(() => AmigaScpDecoder.DecodeToExtendedAdf("NOTSCP1234567890"u8.ToArray()));

        byte[] truncated = new byte[AmigaScpDecoder.FileHeaderBytes];
        "SCP"u8.CopyTo(truncated);
        truncated[5] = 1;
        Assert.Throws<InvalidDataException>(() => AmigaScpDecoder.DecodeToExtendedAdf(truncated));

        byte[] badRevs = new byte[16 + 168 * 4];
        "SCP"u8.CopyTo(badRevs);
        badRevs[5] = 0;
        Assert.Throws<InvalidDataException>(() => AmigaScpDecoder.DecodeToExtendedAdf(badRevs));

        byte[] badEncoding = new byte[16 + 168 * 4];
        "SCP"u8.CopyTo(badEncoding);
        badEncoding[5] = 1;
        badEncoding[9] = 4;
        Assert.Throws<NotSupportedException>(() => AmigaScpDecoder.DecodeToExtendedAdf(badEncoding));
    }

    [Fact]
    public void DecodeToExtendedAdfRejectsMissingTrkMagic()
    {
        byte[] scp = new byte[16 + 168 * 4 + 32];
        "SCP"u8.CopyTo(scp);
        scp[5] = 1;
        scp[6] = 0;
        scp[7] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(scp.AsSpan(16, 4), 16 + 168 * 4);
        "BAD"u8.CopyTo(scp.AsSpan(16 + 168 * 4, 3));

        Assert.Throws<InvalidDataException>(() => AmigaScpDecoder.DecodeToExtendedAdf(scp));
    }

    private static byte[] ExtractExt2Track(byte[] ext2, int trackIndex)
    {
        Assert.True(ext2.AsSpan(0, 8).SequenceEqual("UAE-1ADF"u8));
        int trackCount = BinaryPrimitives.ReadUInt16BigEndian(ext2.AsSpan(10, 2));
        int offset = 12 + trackCount * 12;
        for (int i = 0; i < trackCount; i++)
        {
            int entry = 12 + i * 12;
            uint availableBytes = BinaryPrimitives.ReadUInt32BigEndian(ext2.AsSpan(entry + 4, 4));
            if (i == trackIndex)
            {
                Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(ext2.AsSpan(entry + 2, 2)));
                return ext2.AsSpan(offset, (int)availableBytes).ToArray();
            }
            offset += (int)availableBytes;
        }
        throw new InvalidOperationException($"Track {trackIndex} not found in EXT2 image.");
    }

    private static ushort[] EncodeMfmToFluxWords(byte[] mfmTrack, int cellTicks, int leadingZeros)
    {
        List<ushort> words = new(mfmTrack.Length * 4);
        int run = leadingZeros;
        int totalBits = mfmTrack.Length * 8;
        for (int i = 0; i < totalBits; i++)
        {
            bool one = ((mfmTrack[i >> 3] >> (7 - (i & 7))) & 1) != 0;
            run++;
            if (one)
            {
                int ticks = run * cellTicks;
                while (ticks >= 65536)
                {
                    words.Add(0);
                    ticks -= 65536;
                }
                words.Add((ushort)Math.Max(1, ticks));
                run = 0;
            }
        }
        return [.. words];
    }

    private static byte[] BuildScpImage(
        byte startTrack,
        byte endTrack,
        byte flags,
        byte revolutions,
        Dictionary<int, ushort[]> trackFluxWords)
    {
        const int tableEnd = 16 + 168 * 4;
        using MemoryStream ms = new();
        ms.Write(new byte[tableEnd]);

        byte[] header = new byte[16];
        "SCP"u8.CopyTo(header);
        header[3] = 0x16; // version 1.6
        header[4] = 0x04; // Amiga
        header[5] = revolutions;
        header[6] = startTrack;
        header[7] = endTrack;
        header[8] = flags;
        header[9] = 0; // 16-bit entries
        header[10] = 0; // both heads
        header[11] = 0; // 25 ns resolution

        byte[] table = new byte[168 * 4];
        byte[] trkHdr = new byte[4 + revolutions * 12];
        byte[] wordBytes = new byte[2];

        foreach ((int track, ushort[] flux) in trackFluxWords)
        {
            uint trkOffset = (uint)ms.Position;
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(track * 4, 4), trkOffset);

            Array.Clear(trkHdr);
            "TRK"u8.CopyTo(trkHdr);
            trkHdr[3] = (byte)track;
            uint dataRelOffset = (uint)trkHdr.Length;
            uint duration = 0;
            foreach (ushort w in flux) duration += w == 0 ? 65536u : w;
            BinaryPrimitives.WriteUInt32LittleEndian(trkHdr.AsSpan(4, 4), duration);
            BinaryPrimitives.WriteUInt32LittleEndian(trkHdr.AsSpan(8, 4), (uint)flux.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(trkHdr.AsSpan(12, 4), dataRelOffset);
            ms.Write(trkHdr);

            foreach (ushort w in flux)
            {
                BinaryPrimitives.WriteUInt16BigEndian(wordBytes, w);
                ms.Write(wordBytes);
            }
        }

        byte[] result = ms.ToArray();
        header.CopyTo(result, 0);
        table.CopyTo(result, 16);
        return result;
    }
}
