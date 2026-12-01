using System.IO.Compression;

namespace WpfApp4.Emu.Devices.Printers;

public readonly record struct PixelColor(byte Red, byte Green, byte Blue);

/// <summary>
/// One printed page as an indexed-colour raster (index 0 is white paper, 1 is black ink). Replaces a graphics library:
/// the renderers need only filled rectangles, thick dashed lines for the plotter and a PNG file.
/// </summary>
public sealed class PageBitmap
{
    public const byte Paper = 0;
    public const byte Ink = 1;

    private readonly byte[] _pixels;
    private readonly List<(byte R, byte G, byte B)> _palette = [(255, 255, 255), (0, 0, 0)];

    public PageBitmap(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
        _pixels = new byte[checked(width * height)];
    }

    private PageBitmap(PageBitmap source)
    {
        Width = source.Width;
        Height = source.Height;
        _pixels = (byte[])source._pixels.Clone();
        _palette = [.. source._palette];
    }

    public int Width { get; }

    public int Height { get; }

    public bool HasInk => Array.Exists(_pixels, pixel => pixel != Paper);

    public PageBitmap Copy() => new(this);

    public PixelColor GetPixel(int x, int y)
    {
        var (r, g, b) = _palette[_pixels[y * Width + x]];
        return new PixelColor(r, g, b);
    }

    public byte[] ToPng()
    {
        using var stream = new MemoryStream();
        WritePng(stream);
        return stream.ToArray();
    }

    /// <summary>Palette index of an <c>#RRGGBB</c> colour; the palette grows as pens are used.</summary>
    public byte ColorIndex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        byte Part(int start) => byte.Parse(hex.AsSpan(start, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        var color = (R: Part(1), G: Part(3), B: Part(5));
        int index = _palette.IndexOf(color);
        if (index >= 0) return (byte)index;
        if (_palette.Count >= 256) throw new InvalidOperationException("A page holds at most 256 colours.");
        _palette.Add(color);
        return (byte)(_palette.Count - 1);
    }

    /// <summary>Fills a rectangle given in units that <paramref name="scale"/> converts to pixels. Edges round to the nearest pixel, as a non-antialiased fill does.</summary>
    public void FillRect(double x, double y, double width, double height, double scale, byte color = Ink)
    {
        int left = Math.Max(0, (int)Math.Floor(x * scale + 0.5));
        int top = Math.Max(0, (int)Math.Floor(y * scale + 0.5));
        int right = Math.Min(Width, (int)Math.Floor((x + width) * scale + 0.5));
        int bottom = Math.Min(Height, (int)Math.Floor((y + height) * scale + 0.5));
        for (int row = top; row < bottom; row++)
            Array.Fill(_pixels, color, row * Width + left, Math.Max(0, right - left));
    }

    /// <summary>
    /// A line of round dots along the stroke, in millimetres. <paramref name="dash"/> is the length of both the drawn and the
    /// blank parts of a dashed line (0 draws it solid). Pixels outside <paramref name="clipWidthMm"/> are not drawn.
    /// </summary>
    public void DrawLine(double x1, double y1, double x2, double y2, double widthMm, double dash, double clipWidthMm, double pixelsPerMm, byte color)
    {
        double length = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
        double radius = Math.Max(0.5, widthMm * pixelsPerMm / 2);
        double step = 0.5 / pixelsPerMm;
        int steps = (int)Math.Ceiling(length / step);
        for (int index = 0; index <= steps; index++)
        {
            double at = Math.Min(length, index * step);
            if (dash > 0 && (int)Math.Floor(at / dash) % 2 == 1) continue;
            double t = length == 0 ? 0 : at / length;
            Disc((x1 + (x2 - x1) * t) * pixelsPerMm, (y1 + (y2 - y1) * t) * pixelsPerMm, radius, clipWidthMm * pixelsPerMm, color);
        }
    }

    private void Disc(double centerX, double centerY, double radius, double clipRight, byte color)
    {
        int top = Math.Max(0, (int)Math.Floor(centerY - radius));
        int bottom = Math.Min(Height - 1, (int)Math.Ceiling(centerY + radius));
        int left = Math.Max(0, (int)Math.Floor(centerX - radius));
        int right = Math.Min(Math.Min(Width - 1, (int)Math.Ceiling(clipRight) - 1), (int)Math.Ceiling(centerX + radius));
        for (int row = top; row <= bottom; row++)
            for (int column = left; column <= right; column++)
            {
                double dx = column + 0.5 - centerX, dy = row + 0.5 - centerY;
                if (dx * dx + dy * dy <= radius * radius) _pixels[row * Width + column] = color;
            }
    }

    /// <summary>Writes an 8-bit palette PNG.</summary>
    public void WritePng(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, Width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8; // bit depth
        header[9] = 3; // indexed colour
        WriteChunk(output, "IHDR", header);
        byte[] palette = new byte[_palette.Count * 3];
        for (int index = 0; index < _palette.Count; index++)
        {
            palette[index * 3] = _palette[index].R;
            palette[index * 3 + 1] = _palette[index].G;
            palette[index * 3 + 2] = _palette[index].B;
        }
        WriteChunk(output, "PLTE", palette);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int row = 0; row < Height; row++)
            {
                zlib.WriteByte(0); // filter: none
                zlib.Write(_pixels, row * Width, Width);
            }
        }
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        byte[] length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(name);
        output.Write(data);
        uint crc = Crc32(Crc32(0, name), data);
        byte[] checksum = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(checksum, crc);
        output.Write(checksum);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(uint crc, ReadOnlySpan<byte> data)
    {
        uint c = ~crc;
        foreach (byte value in data) c = CrcTable[(c ^ value) & 0xFF] ^ (c >> 8);
        return ~c;
    }
}
