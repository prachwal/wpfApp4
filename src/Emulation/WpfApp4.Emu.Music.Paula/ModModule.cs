using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Paula;

internal readonly record struct ModSample(
    string Name,
    uint ChipRamOffset,
    int LengthBytes,
    uint LoopStartOffset,
    int LoopLengthBytes,
    byte Finetune,
    byte Volume,
    bool HasLoop);

internal readonly record struct ModCell(byte Sample, ushort Period, byte Effect, byte Param);

/// <summary>Sparsowany moduł Amiga MOD (31-próbkowy ProTracker/NoiseTracker oraz 15-próbkowy SoundTracker).</summary>
internal sealed class ModModule
{
    private const int MaxChipRamBytes = 512 * 1024; // AmigaPaulaAudio adresuje 19 bitów (512 KB Chip RAM)
    public const int Channels = 4;
    public const int RowsPerPattern = 64;
    public const int PatternByteSize = RowsPerPattern * Channels * 4;

    private static readonly string[] Supported4ChTags = ["M.K.", "M!K!", "FLT4", "4CHN", "4FLT"];
    private static readonly string[] UnsupportedMultiChTags =
    [
        "6CHN", "8CHN", "FLT8", "CD81", "OCTA",
        "TDZ1", "TDZ2", "TDZ3", "TDZ4", "TDZ5", "TDZ6", "TDZ7", "TDZ8",
    ];

    private ModModule(
        string title,
        string tag,
        bool is15Sample,
        int songLength,
        byte[] orderTable,
        int patternCount,
        ModCell[] patterns,
        ModSample[] samples,
        byte[] chipRam)
    {
        Title = title;
        Tag = tag;
        Is15Sample = is15Sample;
        SongLength = songLength;
        OrderTable = orderTable;
        PatternCount = patternCount;
        Patterns = patterns;
        Samples = samples;
        ChipRam = chipRam;
    }

    public string Title { get; }
    public string Tag { get; }
    public bool Is15Sample { get; }
    public int SongLength { get; }
    public byte[] OrderTable { get; }
    public int PatternCount { get; }
    public ModCell[] Patterns { get; }
    public ModSample[] Samples { get; } // 1..31 (indeks 0 nieużywany)
    public byte[] ChipRam { get; }

    public ModCell GetCell(int pattern, int row, int channel) =>
        Patterns[(pattern * RowsPerPattern + row) * Channels + channel];

    public static bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        if (data.Length >= 1084)
        {
            string tag = ReadAsciiTag(data.Slice(1080, 4));
            if (IsSupported4ChTag(tag) || IsUnsupportedMultiChTag(tag))
            {
                return true;
            }
        }

        if (!string.Equals(Path.GetExtension(fileName ?? ""), ".mod", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryValidate15Sample(data, out _);
    }

    public static ModModule Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 600)
        {
            throw new MusicFormatException("Plik MOD jest za krótki.");
        }

        string tag = data.Length >= 1084 ? ReadAsciiTag(data.AsSpan(1080, 4)) : string.Empty;
        if (tag.Length == 4)
        {
            if (IsUnsupportedMultiChTag(tag))
            {
                throw new MusicFormatException("Obsługiwane są tylko 4-kanałowe moduły Amigi (układ Paula ma 4 kanały).");
            }

            if (IsSupported4ChTag(tag))
            {
                return ParseInternal(data, sampleCount: 31, is15Sample: false, tag);
            }
        }

        if (TryValidate15Sample(data, out _))
        {
            return ParseInternal(data, sampleCount: 15, is15Sample: true, "ST15");
        }

        if (tag.Length == 4 && LooksLikeOtherChannelTag(tag))
        {
            throw new MusicFormatException("Obsługiwane są tylko 4-kanałowe moduły Amigi (układ Paula ma 4 kanały).");
        }

        throw new MusicFormatException("Nieprawidłowy lub nieobsługiwany format modułu MOD.");
    }

    private static ModModule ParseInternal(byte[] data, int sampleCount, bool is15Sample, string tag)
    {
        int headerSize = is15Sample ? 600 : 1084;
        int songLengthOffset = 20 + sampleCount * 30;
        int orderOffset = songLengthOffset + 2;

        int songLength = data[songLengthOffset];
        if (songLength is < 1 or > 128)
        {
            throw new MusicFormatException($"Nieprawidłowa długość utworu MOD: {songLength}.");
        }

        byte[] orderTable = new byte[128];
        data.AsSpan(orderOffset, 128).CopyTo(orderTable);

        int maxPattern = 0;
        for (int i = 0; i < 128; i++)
        {
            if (orderTable[i] > maxPattern)
            {
                maxPattern = orderTable[i];
            }
        }

        int patternCount = maxPattern + 1;
        if (patternCount > 128 || (is15Sample && patternCount > 64))
        {
            throw new MusicFormatException($"Nieprawidłowa liczba wzorców w module MOD: {patternCount}.");
        }

        int patternsSize = patternCount * PatternByteSize;
        if (data.Length < headerSize + patternsSize)
        {
            throw new MusicFormatException("Plik MOD jest ucięty w sekcji wzorców.");
        }

        // Najpierw obliczamy rozmiar Chip RAM: słowa 0..1 to 2-bajtowa cisza pod adresem 0.
        var samples = new ModSample[32];
        int totalChipRam = 2;
        var rawHeaders = new (string Name, int LengthBytes, int LoopStartRaw, int LoopLengthBytes, byte Finetune, byte Volume)[sampleCount + 1];

        for (int i = 1; i <= sampleCount; i++)
        {
            int off = 20 + (i - 1) * 30;
            string name = ReadText(data.AsSpan(off, 22));
            ushort lenWords = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 22, 2));
            byte finetune = (byte)(data[off + 24] & 0x0F);
            byte volume = Math.Min((byte)64, data[off + 25]);
            ushort loopStartRaw = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 26, 2));
            ushort loopLenWords = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 28, 2));

            int lengthBytes = lenWords * 2;
            int loopLengthBytes = loopLenWords * 2;
            rawHeaders[i] = (name, lengthBytes, loopStartRaw, loopLengthBytes, finetune, volume);
            totalChipRam += lengthBytes;
        }

        if (totalChipRam > MaxChipRamBytes)
        {
            throw new MusicFormatException("Łączny rozmiar próbek przekracza 512 KB pamięci Chip RAM układu Paula.");
        }

        byte[] chipRam = new byte[totalChipRam];
        int sampleDataOffset = headerSize + patternsSize;
        uint chipRamCursor = 2;

        for (int i = 1; i <= sampleCount; i++)
        {
            var hdr = rawHeaders[i];
            int lengthBytes = hdr.LengthBytes;
            uint startOffset = chipRamCursor;

            if (lengthBytes > 0 && sampleDataOffset < data.Length)
            {
                int copyLen = Math.Min(lengthBytes, data.Length - sampleDataOffset);
                data.AsSpan(sampleDataOffset, copyLen).CopyTo(chipRam.AsSpan((int)chipRamCursor));
                sampleDataOffset += copyLen;
            }

            chipRamCursor += (uint)lengthBytes;

            // W oryginalnym SoundTrackerze (15 próbek) loopStart bywał zapisywany w bajtach zamiast słów.
            int loopStartBytes = is15Sample && hdr.LoopStartRaw * 2 >= lengthBytes && hdr.LoopStartRaw < lengthBytes
                ? hdr.LoopStartRaw
                : hdr.LoopStartRaw * 2;

            bool hasLoop = lengthBytes > 0 && hdr.LoopLengthBytes > 2;
            uint loopStartOffset = 0;
            int loopLengthBytes = 2;

            if (hasLoop)
            {
                loopStartBytes = Math.Clamp(loopStartBytes, 0, Math.Max(0, lengthBytes - 2));
                int maxLoopLen = lengthBytes - loopStartBytes;
                loopLengthBytes = Math.Clamp(hdr.LoopLengthBytes, 2, maxLoopLen);
                // Wyrównanie do słowa 16-bitowego
                loopLengthBytes &= ~1;
                if (loopLengthBytes <= 2)
                {
                    hasLoop = false;
                    loopStartOffset = 0;
                    loopLengthBytes = 2;
                }
                else
                {
                    loopStartOffset = startOffset + (uint)loopStartBytes;
                }
            }

            samples[i] = new ModSample(
                hdr.Name,
                startOffset,
                lengthBytes,
                loopStartOffset,
                loopLengthBytes,
                hdr.Finetune,
                hdr.Volume,
                hasLoop);
        }

        var patterns = new ModCell[patternCount * RowsPerPattern * Channels];
        int pOff = headerSize;
        for (int idx = 0; idx < patterns.Length; idx++)
        {
            byte b0 = data[pOff];
            byte b1 = data[pOff + 1];
            byte b2 = data[pOff + 2];
            byte b3 = data[pOff + 3];
            pOff += 4;

            byte sample = (byte)((b0 & 0xF0) | (b2 >> 4));
            ushort period = (ushort)(((b0 & 0x0F) << 8) | b1);
            byte effect = (byte)(b2 & 0x0F);
            patterns[idx] = new ModCell(sample, period, effect, b3);
        }

        string title = ReadText(data.AsSpan(0, 20));
        return new ModModule(title, tag, is15Sample, songLength, orderTable, patternCount, patterns, samples, chipRam);
    }

    private static bool TryValidate15Sample(ReadOnlySpan<byte> data, out int patternCount)
    {
        patternCount = 0;
        if (data.Length < 600) return false;

        int songLength = data[470];
        if (songLength is < 1 or > 128) return false;

        for (int i = 0; i < 15; i++)
        {
            byte volume = data[20 + i * 30 + 25];
            if (volume > 64) return false;
        }

        int maxPattern = 0;
        for (int i = 0; i < 128; i++)
        {
            byte pat = data[472 + i];
            if (pat > maxPattern) maxPattern = pat;
        }

        patternCount = maxPattern + 1;
        if (patternCount > 64) return false;

        return data.Length >= 600 + patternCount * PatternByteSize;
    }

    private static bool IsSupported4ChTag(string tag) => Supported4ChTags.Contains(tag, StringComparer.Ordinal);

    private static bool IsUnsupportedMultiChTag(string tag) => UnsupportedMultiChTags.Contains(tag, StringComparer.Ordinal);

    private static bool LooksLikeOtherChannelTag(string tag)
    {
        if (tag.Length != 4) return false;
        return (tag.EndsWith("CHN", StringComparison.Ordinal) && char.IsDigit(tag[0]))
            || (tag.EndsWith("CH", StringComparison.Ordinal) && char.IsDigit(tag[0]) && char.IsDigit(tag[1]));
    }

    private static string ReadAsciiTag(ReadOnlySpan<byte> bytes)
    {
        Span<char> chars = stackalloc char[4];
        for (int i = 0; i < 4; i++)
        {
            chars[i] = (char)bytes[i];
        }

        return new string(chars);
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        int len = bytes.IndexOf((byte)0);
        ReadOnlySpan<byte> slice = len >= 0 ? bytes[..len] : bytes;
        var sb = new StringBuilder(slice.Length);
        foreach (byte b in slice)
        {
            sb.Append(b is >= 0x20 and < 0x7F ? (char)b : ' ');
        }

        return sb.ToString().Trim();
    }
}
