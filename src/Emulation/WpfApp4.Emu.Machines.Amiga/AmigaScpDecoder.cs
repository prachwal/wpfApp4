using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Decodes SuperCard Pro (<c>.scp</c>) raw magnetic flux images into UAE extended ADF (<c>UAE-1ADF</c> EXT2)
/// raw MFM tracks suitable for <see cref="AmigaFloppy.InsertExtendedAdf"/>.
/// </summary>
public static class AmigaScpDecoder
{
    public const int FileHeaderBytes = 16;
    private const int MaxTrackSlots = 168;
    private const int TrackTableBytes = MaxTrackSlots * 4;
    private const int MinHeaderBytes = FileHeaderBytes + TrackTableBytes;
    private const int MaxRevolutions = 5;
    private const int OutputTracks = AmigaExtendedDisk.MaxTracks;
    private const int MaxTrackBits = AmigaExtendedDisk.MaxTrackBytesLimit * 8;
    private const double BaseTicksPerSecond = 40_000_000.0; // 25 ns per tick
    private const double AmigaDdBitcellSeconds = 2.0e-6; // 500 kbps MFM clock
    private const uint AmigaSyncLong = 0x44894489u;
    private const ushort AmigaSyncWord = AmigaMfm.SyncWord;

    private static ReadOnlySpan<byte> ScpMagic => "SCP"u8;
    private static ReadOnlySpan<byte> TrkMagic => "TRK"u8;
    private static ReadOnlySpan<byte> Ext2Magic => "UAE-1ADF"u8;

    public static bool IsScp(ReadOnlySpan<byte> data) =>
        data.Length >= FileHeaderBytes && data[..3].SequenceEqual(ScpMagic);

    /// <summary>
    /// Parses an SCP flux image and returns a read-only <c>UAE-1ADF</c> (EXT2) byte array containing
    /// decoded raw MFM tracks aligned to the Amiga sync word when present.
    /// </summary>
    public static byte[] DecodeToExtendedAdf(byte[] scpData)
    {
        ArgumentNullException.ThrowIfNull(scpData);
        if (scpData.Length < FileHeaderBytes || !scpData.AsSpan(0, 3).SequenceEqual(ScpMagic))
            throw new InvalidDataException("Not a SuperCard Pro (SCP) image.");
        if (scpData.Length < MinHeaderBytes)
            throw new InvalidDataException("Truncated SCP header or track table.");

        byte revolutions = scpData[5];
        byte startTrack = scpData[6];
        byte endTrack = scpData[7];
        byte flags = scpData[8];
        byte bitCellEncoding = scpData[9];
        byte resolution = scpData[11];

        if (revolutions is 0 or > MaxRevolutions)
            throw new InvalidDataException($"Invalid SCP revolution count: {revolutions}.");
        if (startTrack > endTrack || endTrack >= MaxTrackSlots)
            throw new InvalidDataException($"Invalid SCP track range: {startTrack}..{endTrack}.");
        if (bitCellEncoding is not (0 or 8))
            throw new NotSupportedException($"Unsupported SCP bit cell encoding: {bitCellEncoding}.");

        bool is360Rpm = (flags & 0x04) != 0;
        double tickSeconds = (resolution + 1) / BaseTicksPerSecond;
        double nominalCellTicks = (AmigaDdBitcellSeconds * (is360Rpm ? 300.0 / 360.0 : 1.0)) / tickSeconds;

        byte[]?[] trackData = new byte[OutputTracks][];
        uint[] trackBits = new uint[OutputTracks];
        long totalPayloadBytes = 0;

        int entrySize = bitCellEncoding == 8 ? 1 : 2;
        int maxTrack = Math.Min((int)endTrack, OutputTracks - 1);

        for (int track = startTrack; track <= maxTrack; track++)
        {
            uint trkOffset = BinaryPrimitives.ReadUInt32LittleEndian(scpData.AsSpan(FileHeaderBytes + track * 4, 4));
            if (trkOffset == 0) continue;

            if ((long)trkOffset + 4 + (long)revolutions * 12 > scpData.Length)
                throw new InvalidDataException($"Truncated SCP TRK header for track {track}.");

            int trkPos = (int)trkOffset;
            if (!scpData.AsSpan(trkPos, 3).SequenceEqual(TrkMagic))
                throw new InvalidDataException($"Missing TRK magic for SCP track {track}.");

            uint chosenCount = 0;
            uint chosenRelOffset = 0;
            for (int rev = 0; rev < revolutions; rev++)
            {
                int revPos = trkPos + 4 + rev * 12;
                uint bitcellCount = BinaryPrimitives.ReadUInt32LittleEndian(scpData.AsSpan(revPos + 4, 4));
                uint relDataOffset = BinaryPrimitives.ReadUInt32LittleEndian(scpData.AsSpan(revPos + 8, 4));
                if (bitcellCount > 0)
                {
                    chosenCount = bitcellCount;
                    chosenRelOffset = relDataOffset;
                    break;
                }
            }

            if (chosenCount == 0) continue;

            long fluxStart = (long)trkPos + chosenRelOffset;
            long fluxBytes = (long)chosenCount * entrySize;
            if (fluxStart < trkPos || fluxStart + fluxBytes > scpData.Length)
                throw new InvalidDataException($"Truncated SCP flux data for track {track}.");

            ReadOnlySpan<byte> fluxSpan = scpData.AsSpan((int)fluxStart, (int)fluxBytes);
            byte[] mfm = DecodeFluxToMfm(fluxSpan, bitCellEncoding == 8, nominalCellTicks, out uint bits);
            if (bits == 0) continue;

            AlignToSyncWord(mfm, (int)bits);
            trackData[track] = mfm;
            trackBits[track] = bits;
            totalPayloadBytes += mfm.Length;
        }

        return BuildExt2Image(trackData, trackBits, totalPayloadBytes);
    }

    private static byte[] DecodeFluxToMfm(
        ReadOnlySpan<byte> fluxSpan,
        bool is8Bit,
        double nominalCellTicks,
        out uint bitCount)
    {
        byte[] buffer = new byte[AmigaExtendedDisk.MaxTrackBytesLimit];
        int bits = 0;
        double cell = nominalCellTicks;
        double minCell = nominalCellTicks * 0.75;
        double maxCell = nominalCellTicks * 1.25;
        ulong overflow = 0;
        int entrySize = is8Bit ? 1 : 2;
        ulong overflowStep = is8Bit ? 256UL : 65536UL;

        for (int pos = 0; pos + entrySize <= fluxSpan.Length && bits < MaxTrackBits; pos += entrySize)
        {
            uint raw = is8Bit ? fluxSpan[pos] : BinaryPrimitives.ReadUInt16BigEndian(fluxSpan.Slice(pos, 2));
            if (raw == 0)
            {
                overflow += overflowStep;
                continue;
            }

            double t = overflow + raw;
            overflow = 0;
            if (t <= 0) continue;

            int zeros = 0;
            while (t >= cell * 1.5 && bits < MaxTrackBits)
            {
                // Bit is already 0 in zero-initialized buffer.
                bits++;
                t -= cell;
                zeros++;
                if (zeros >= 32) break;
            }

            if (bits < MaxTrackBits)
            {
                buffer[bits >> 3] |= (byte)(0x80 >> (bits & 7));
                bits++;
            }

            // Update PLL period only on normal MFM run lengths (2T..4T => 1..3 zeros).
            if (zeros is >= 1 and <= 3)
            {
                double err = t - cell;
                cell = Math.Clamp(cell + err * 0.05, minCell, maxCell);
            }
        }

        bitCount = (uint)bits;
        if (bits == 0) return [];

        int evenBytes = (((bits + 7) / 8) + 1) & ~1;
        evenBytes = Math.Min(evenBytes, AmigaExtendedDisk.MaxTrackBytesLimit);
        byte[] result = new byte[evenBytes];
        buffer.AsSpan(0, evenBytes).CopyTo(result);
        return result;
    }

    // AmigaFloppy reads 16-bit words sequentially rather than shifting individual bits,
    // so rotate the decoded track left by (syncBit & 15) to align $4489 on a word boundary.
    private static void AlignToSyncWord(byte[] mfm, int bitCount)
    {
        if (bitCount < 16) return;

        int syncBit = FindBitPattern(mfm, bitCount, AmigaSyncLong, 32);
        if (syncBit < 0)
            syncBit = FindBitPattern(mfm, bitCount, AmigaSyncWord, 16);

        if (syncBit <= 0) return;
        int shift = syncBit & 15;
        if (shift == 0) return;

        int byteCount = mfm.Length;
        byte[] rotated = new byte[byteCount];
        for (int i = 0; i < bitCount; i++)
        {
            int src = (i + shift) % bitCount;
            if (((mfm[src >> 3] >> (7 - (src & 7))) & 1) != 0)
                rotated[i >> 3] |= (byte)(0x80 >> (i & 7));
        }
        rotated.CopyTo(mfm, 0);
    }

    private static int FindBitPattern(byte[] mfm, int bitCount, uint pattern, int patternBits)
    {
        if (bitCount < patternBits) return -1;
        uint mask = patternBits == 32 ? uint.MaxValue : (1u << patternBits) - 1;
        uint window = 0;
        for (int i = 0; i < bitCount; i++)
        {
            uint bit = (uint)((mfm[i >> 3] >> (7 - (i & 7))) & 1);
            window = ((window << 1) | bit) & mask;
            if (i >= patternBits - 1 && window == pattern)
                return i - patternBits + 1;
        }
        return -1;
    }

    private static byte[] BuildExt2Image(byte[]?[] trackData, uint[] trackBits, long totalPayloadBytes)
    {
        const int headerSize = 12 + OutputTracks * 12;
        byte[] ext2 = new byte[headerSize + totalPayloadBytes];
        Ext2Magic.CopyTo(ext2);
        BinaryPrimitives.WriteUInt16BigEndian(ext2.AsSpan(10, 2), OutputTracks);

        int payloadPos = headerSize;
        for (int i = 0; i < OutputTracks; i++)
        {
            int entry = 12 + i * 12;
            byte[]? mfm = trackData[i];
            if (mfm is null || trackBits[i] == 0)
            {
                // Empty AmigaDOS track entry (type 0, length 0).
                BinaryPrimitives.WriteUInt16BigEndian(ext2.AsSpan(entry + 2, 2), 0);
                BinaryPrimitives.WriteUInt32BigEndian(ext2.AsSpan(entry + 4, 4), 0);
                BinaryPrimitives.WriteUInt32BigEndian(ext2.AsSpan(entry + 8, 4), 0);
                continue;
            }

            BinaryPrimitives.WriteUInt16BigEndian(ext2.AsSpan(entry + 2, 2), 1); // raw MFM
            BinaryPrimitives.WriteUInt32BigEndian(ext2.AsSpan(entry + 4, 4), (uint)mfm.Length);
            BinaryPrimitives.WriteUInt32BigEndian(ext2.AsSpan(entry + 8, 4), trackBits[i]);
            mfm.CopyTo(ext2.AsSpan(payloadPos, mfm.Length));
            payloadPos += mfm.Length;
        }

        return ext2;
    }
}
