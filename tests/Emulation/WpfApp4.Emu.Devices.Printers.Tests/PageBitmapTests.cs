using System.IO.Compression;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class PageBitmapTests
{
    [Fact]
    public void FillRect_RoundsEdgesToTheNearestPixel()
    {
        var page = new PageBitmap(10, 10);
        page.FillRect(2.4, 3.6, 1.8, 1.0, 1.0); // 2.4..4.2 rounds to columns 2..3, row 4

        Assert.Equal(new PixelColor(0, 0, 0), page.GetPixel(2, 4));
        Assert.Equal(new PixelColor(0, 0, 0), page.GetPixel(3, 4));
        Assert.Equal(new PixelColor(255, 255, 255), page.GetPixel(4, 4));
        Assert.Equal(new PixelColor(255, 255, 255), page.GetPixel(2, 3));
        Assert.Equal(new PixelColor(255, 255, 255), page.GetPixel(2, 5));
    }

    [Fact]
    public void FillRect_ClipsToThePage()
    {
        var page = new PageBitmap(4, 4);
        page.FillRect(-5, -5, 100, 100, 1.0);

        Assert.True(page.HasInk);
        Assert.Equal(new PixelColor(0, 0, 0), page.GetPixel(3, 3));
    }

    [Fact]
    public void Copy_IsIndependentOfTheOriginal()
    {
        var page = new PageBitmap(4, 4);
        var copy = page.Copy();
        page.FillRect(0, 0, 4, 4, 1.0);

        Assert.True(page.HasInk);
        Assert.False(copy.HasInk);
    }

    [Fact]
    public void Png_HasValidChunksAndTheSamePixels()
    {
        var page = new PageBitmap(3, 2);
        page.FillRect(1, 0, 1, 1, 1.0);
        byte[] png = page.ToPng();

        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var chunks = ReadChunks(png);
        Assert.Equal(["IHDR", "PLTE", "IDAT", "IEND"], chunks.Select(chunk => chunk.Type));
        foreach (var (type, data, crc) in chunks)
            Assert.Equal(Crc(type, data), crc);
        byte[] header = chunks[0].Data;
        Assert.Equal(3, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header));
        Assert.Equal(2, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)));
        using var inflated = new ZLibStream(new MemoryStream(chunks[2].Data), CompressionMode.Decompress);
        using var rows = new MemoryStream();
        inflated.CopyTo(rows);
        Assert.Equal(new byte[] { 0, 0, 1, 0, 0, 0, 0, 0 }, rows.ToArray()); // two rows, each with a filter byte
    }

    [Fact]
    public void ColorIndex_ReusesPensAndDrawLineUsesThem()
    {
        var page = new PageBitmap(100, 100);
        byte red = page.ColorIndex("#cc0000");
        Assert.Equal(red, page.ColorIndex("#cc0000"));
        Assert.NotEqual(red, page.ColorIndex("#008000"));

        page.DrawLine(2, 2, 20, 2, widthMm: 1, dash: 0, clipWidthMm: 96, pixelsPerMm: 2, red);

        Assert.Equal(new PixelColor(0xCC, 0, 0), page.GetPixel(20, 4));
        Assert.Equal(new PixelColor(255, 255, 255), page.GetPixel(20, 20));
    }

    [Fact]
    public void DrawLine_Dashed_LeavesGaps()
    {
        var page = new PageBitmap(100, 20);
        page.DrawLine(0, 5, 40, 5, widthMm: 1, dash: 5, clipWidthMm: 96, pixelsPerMm: 1, PageBitmap.Ink);

        Assert.Equal(new PixelColor(0, 0, 0), page.GetPixel(2, 5));
        Assert.Equal(new PixelColor(255, 255, 255), page.GetPixel(7, 5));
        Assert.Equal(new PixelColor(0, 0, 0), page.GetPixel(12, 5));
    }

    private static List<(string Type, byte[] Data, uint Crc)> ReadChunks(byte[] png)
    {
        var chunks = new List<(string, byte[], uint)>();
        int at = 8;
        while (at < png.Length)
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            chunks.Add((type, png[(at + 8)..(at + 8 + length)], System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length))));
            at += 12 + length;
        }
        return chunks;
    }

    // Bitwise CRC-32 of the PNG spec, written differently from the production table on purpose.
    private static uint Crc(string type, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in System.Text.Encoding.ASCII.GetBytes(type).Concat(data))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}
