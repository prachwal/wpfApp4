using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Abstractions.Tests;

internal static class TestPrintouts
{
    /// <summary>A valid 8-bit palette PNG page: <paramref name="rows"/> are palette indices (white, black, red), one array per row.</summary>
    public static PrintoutPage Page(int dpi, params byte[][] rows)
    {
        int width = rows[0].Length;
        var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            foreach (byte[] row in rows)
            {
                zlib.WriteByte(0);
                zlib.Write(row);
            }
        }

        var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), rows.Length);
        header[8] = 8;
        header[9] = 3;
        Chunk(png, "IHDR", header);
        Chunk(png, "PLTE", [255, 255, 255, 0, 0, 0, 0xCC, 0, 0]);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return new PrintoutPage(width, rows.Length, dpi, png.ToArray());
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        output.Write(Encoding.ASCII.GetBytes(type));
        output.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte value in Encoding.ASCII.GetBytes(type).Concat(data)) // WPF's decoder checks the CRC
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }

        byte[] checksum = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, ~crc);
        output.Write(checksum);
    }
}
