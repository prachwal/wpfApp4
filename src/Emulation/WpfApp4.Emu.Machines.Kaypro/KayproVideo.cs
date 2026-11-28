using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 80×24 text video RAM (<c>$3000–$3BFF</c>, 128-byte line stride) with BGRA32 CRT rasterizer.
/// </summary>
public sealed class KayproVideo : IMemoryMapped, IMachineDisplay
{
    public const int Columns = 80;
    public const int Rows = 24;
    public const int LineStride = 128;
    public const int MemorySize = LineStride * Rows;
    public const int GlyphWidth = KayproFont.GlyphWidth;
    public const int GlyphHeight = KayproFont.GlyphHeight;
    public const int FrameWidth = Columns * GlyphWidth;
    public const int FrameHeight = Rows * GlyphHeight;
    public const uint DefaultForegroundBgra = 0xFFF4F8F4u;
    public const uint DefaultBackgroundBgra = 0xFF0A0D0Au;

    private readonly Lock _gate = new();
    private readonly byte[] _memory = new byte[MemorySize];
    private readonly byte[] _cells = new byte[Columns * Rows];
    private long _frameVersion;

    public KayproVideo()
    {
        Reset();
    }

    public string Name => "Kaypro II video RAM";

    public long FrameVersion
    {
        get
        {
            lock (_gate)
            {
                return _frameVersion;
            }
        }
    }

    public ReadOnlySpan<byte> TextCells => _cells;

    int IMachineDisplay.Columns => Columns;

    int IMachineDisplay.Rows => Rows;

    public byte Read(uint offset)
    {
        lock (_gate)
        {
            return offset < MemorySize ? _memory[offset] : (byte)0xFF;
        }
    }

    public void Write(uint offset, byte value)
    {
        lock (_gate)
        {
            if (offset >= MemorySize || _memory[offset] == value)
            {
                return;
            }

            _memory[offset] = value;
            int row = (int)offset / LineStride;
            int column = (int)offset % LineStride;
            if (column >= Columns)
            {
                return;
            }

            _cells[(row * Columns) + column] = value;
            _frameVersion++;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Fill(_memory, (byte)' ');
            Array.Fill(_cells, (byte)' ');
            _frameVersion++;
        }
    }

    public long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != _cells.Length)
        {
            throw new ArgumentException($"Destination buffer must have {_cells.Length} cells.", nameof(destination));
        }

        lock (_gate)
        {
            _cells.CopyTo(destination);
            return _frameVersion;
        }
    }

    public byte[] CaptureMemory()
    {
        lock (_gate)
        {
            return (byte[])_memory.Clone();
        }
    }

    public void RestoreMemory(ReadOnlySpan<byte> source)
    {
        if (source.Length < 2048)
        {
            throw new ArgumentException("Kaypro video RAM snapshot must contain at least 2048 bytes.", nameof(source));
        }

        lock (_gate)
        {
            Array.Fill(_memory, (byte)' ');
            int count = Math.Min(source.Length, _memory.Length);
            source[..count].CopyTo(_memory);
            for (int row = 0; row < Rows; row++)
            {
                _memory.AsSpan(row * LineStride, Columns).CopyTo(_cells.AsSpan(row * Columns, Columns));
            }

            _frameVersion++;
        }
    }

    public string ReadScreenText()
    {
        Span<byte> cells = stackalloc byte[Columns * Rows];
        _ = CopyTextCellsTo(cells);

        List<string> lines = new(Rows);
        for (int row = 0; row < Rows; row++)
        {
            ReadOnlySpan<byte> rowBytes = cells.Slice(row * Columns, Columns);
            int lastNonSpace = Columns - 1;
            while (lastNonSpace >= 0)
            {
                byte ch = (byte)(rowBytes[lastNonSpace] & 0x7F);
                if (ch is not (byte)' ' and not 0)
                {
                    break;
                }

                lastNonSpace--;
            }

            if (lastNonSpace < 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            StringBuilder sb = new(lastNonSpace + 1);
            for (int col = 0; col <= lastNonSpace; col++)
            {
                byte ch = (byte)(rowBytes[col] & 0x7F);
                _ = sb.Append(ch is >= 0x20 and <= 0x7E ? (char)ch : ' ');
            }

            lines.Add(sb.ToString());
        }

        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public long RenderFrame(
        Span<uint> destination,
        ReadOnlySpan<byte> fontBytes,
        uint foregroundBgra = DefaultForegroundBgra,
        uint backgroundBgra = DefaultBackgroundBgra)
    {
        if (destination.Length < FrameWidth * FrameHeight)
        {
            throw new ArgumentException($"Destination buffer must hold at least {FrameWidth * FrameHeight} pixels.", nameof(destination));
        }

        if (fontBytes.Length < KayproFont.ExpectedByteLength)
        {
            throw new ArgumentException($"Font buffer must contain at least {KayproFont.ExpectedByteLength} bytes.", nameof(fontBytes));
        }

        Span<byte> cells = stackalloc byte[Columns * Rows];
        long version = CopyTextCellsTo(cells);

        for (int row = 0; row < Rows; row++)
        {
            int cellRowOffset = row * Columns;
            int pixelRowBase = row * GlyphHeight * FrameWidth;

            for (int col = 0; col < Columns; col++)
            {
                byte rawCell = cells[cellRowOffset + col];
                bool inverse = (rawCell & 0x80) != 0;
                uint fg = inverse ? backgroundBgra : foregroundBgra;
                uint bg = inverse ? foregroundBgra : backgroundBgra;
                int glyphOffset = (rawCell & 0x7F) * GlyphHeight;
                int pixelXBase = col * GlyphWidth;

                for (int gy = 0; gy < GlyphHeight; gy++)
                {
                    byte bits = fontBytes[glyphOffset + gy];
                    int rowStart = pixelRowBase + (gy * FrameWidth) + pixelXBase;
                    for (int gx = 0; gx < GlyphWidth; gx++)
                    {
                        destination[rowStart + gx] = (bits & (0x80 >> gx)) != 0 ? fg : bg;
                    }
                }
            }
        }

        return version;
    }

    public void Advance(long cycles)
    {
    }
}
