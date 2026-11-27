namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Commodore 1541 4-to-5 GCR symbol packing. Sector framing and disk timing are separate layers.</summary>
public static class Commodore1541Gcr
{
    private static readonly byte[] EncodeTable =
    [
        0x0A, 0x0B, 0x12, 0x13, 0x0E, 0x0F, 0x16, 0x17,
        0x09, 0x19, 0x1A, 0x1B, 0x0D, 0x1D, 0x1E, 0x15
    ];

    private static readonly sbyte[] DecodeTable = CreateDecodeTable();

    public static byte[] Encode(ReadOnlySpan<byte> data)
    {
        var encoded = new byte[(data.Length * 10 + 7) / 8];
        var bitOffset = 0;
        foreach (var value in data)
        {
            WriteSymbol(encoded, ref bitOffset, EncodeTable[value >> 4]);
            WriteSymbol(encoded, ref bitOffset, EncodeTable[value & 0x0F]);
        }
        return encoded;
    }

    public static byte[] Decode(ReadOnlySpan<byte> encoded, int decodedLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decodedLength);
        var expectedLength = (decodedLength * 10 + 7) / 8;
        if (encoded.Length != expectedLength)
            throw new ArgumentException("Encoded GCR length does not match the requested decoded length.", nameof(encoded));

        var data = new byte[decodedLength];
        var bitOffset = 0;
        for (var index = 0; index < decodedLength; index++)
        {
            var high = ReadSymbol(encoded, ref bitOffset);
            var low = ReadSymbol(encoded, ref bitOffset);
            if (high < 0 || low < 0)
                throw new InvalidDataException("Encoded data contains an invalid Commodore GCR symbol.");
            data[index] = (byte)((high << 4) | low);
        }
        return data;
    }

    private static void WriteSymbol(Span<byte> destination, ref int bitOffset, byte symbol)
    {
        for (var bit = 4; bit >= 0; bit--, bitOffset++)
            if (((symbol >> bit) & 1) != 0)
                destination[bitOffset >> 3] |= (byte)(0x80 >> (bitOffset & 7));
    }

    private static int ReadSymbol(ReadOnlySpan<byte> source, ref int bitOffset)
    {
        var symbol = 0;
        for (var bit = 0; bit < 5; bit++, bitOffset++)
            symbol = (symbol << 1) | ((source[bitOffset >> 3] >> (7 - (bitOffset & 7))) & 1);
        return DecodeTable[symbol];
    }

    private static sbyte[] CreateDecodeTable()
    {
        var table = new sbyte[32];
        Array.Fill(table, (sbyte)-1);
        for (var value = 0; value < EncodeTable.Length; value++)
            table[EncodeTable[value]] = (sbyte)value;
        return table;
    }
}

