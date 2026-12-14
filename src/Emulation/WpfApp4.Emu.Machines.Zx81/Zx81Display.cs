using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 monochrome display surface: 256 × 192 pixels, one byte (0 or 1) per pixel — same 32×24
/// character layout as the ZX80. <see cref="WriteScanline"/> receives one decoded TV line — one byte
/// per 8-pixel character cell, MSB first (bit 7 = leftmost pixel) — exactly the output format of
/// <see cref="Zx81Ula"/>. A version counter bumped on every written scanline lets the host skip
/// unchanged frames.
/// </summary>
public sealed class Zx81Display
{
    public const int Width = 256;
    public const int Height = 192;

    private readonly byte[] _pixels = new byte[Width * Height];
    private long _version;

    /// <summary>Changed on every written scanline; the host's frame-change check.</summary>
    public long Version => _version;

    public void Reset()
    {
        Array.Clear(_pixels);
        _version++;
    }

    /// <summary>Writes one decoded TV line into the pixel surface.</summary>
    public void WriteScanline(int row, ReadOnlySpan<byte> columns)
    {
        if ((uint)row >= Height)
        {
            return;
        }

        int maxColumns = Math.Min(columns.Length, Width / 8);
        int rowStart = row * Width;
        for (int col = 0; col < maxColumns; col++)
        {
            byte bits = columns[col];
            int columnStart = rowStart + col * 8;
            for (int bit = 0; bit < 8; bit++)
            {
                _pixels[columnStart + bit] = (byte)((bits >> (7 - bit)) & 1);
            }
        }

        _version++;
    }

    /// <summary>Copies the surface as opaque BGRA (0 = black, 1 = white) and returns its version.</summary>
    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Width * Height)
        {
            throw new ArgumentException($"The ZX81 frame buffer must be {Width}x{Height}.", nameof(argb));
        }

        for (int i = 0; i < _pixels.Length; i++)
        {
            argb[i] = _pixels[i] != 0 ? 0xFFFFFFFF : 0xFF000000;
        }

        return _version;
    }
}
