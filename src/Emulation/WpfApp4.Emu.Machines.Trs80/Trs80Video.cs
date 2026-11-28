using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// 1 KiB of video memory at $3C00 shown as 64x16 cells. The stock machine has seven memory chips: bit 6 is not
/// stored but made as NOR(bit 5, bit 7). The Level II ROM relies on it and writes the letter A as $01.
/// Bit 3 of port $FF selects 32 wide characters: only every second byte of a row is shown (as modelled by MAME,
/// trs80_v.cpp). Codes 128-255 are the 2x3 block graphics.
/// </summary>
public sealed class Trs80Video : IMemoryMapped
{
    public const int MemoryLength = 1024;
    public const int Rows = 16;

    private readonly byte[] _memory = CreateBlank();
    private bool _wide;

    public string Name => "TRS-80 video RAM";

    /// <summary>Changes whenever the picture changes.</summary>
    public long FrameVersion { get; private set; }

    /// <summary>True in the 32 characters per line mode.</summary>
    public bool WideCharacters
    {
        get => _wide;
        set
        {
            if (_wide != value)
            {
                _wide = value;
                FrameVersion++;
            }
        }
    }

    public int Columns => _wide ? 32 : 64;

    public ReadOnlySpan<byte> Memory => _memory;

    public byte Read(uint offset) => offset < MemoryLength ? _memory[offset] : (byte)0xFF;

    public void Write(uint offset, byte value)
    {
        value = WithSynthesizedBit6(value);
        if (offset < MemoryLength && _memory[offset] != value)
        {
            _memory[offset] = value;
            FrameVersion++;
        }
    }

    /// <summary>Copies the visible cells, <see cref="Columns"/> per row.</summary>
    public void CopyVisibleCells(Span<byte> destination)
    {
        if (destination.Length != Columns * Rows)
        {
            throw new ArgumentException("The buffer must match the visible grid.", nameof(destination));
        }

        int step = _wide ? 2 : 1;
        for (int i = 0; i < destination.Length; i++)
        {
            destination[i] = _memory[i * step];
        }
    }

    /// <summary>The visible text, one line per row; block graphics and control codes read as spaces.</summary>
    public string ReadText()
    {
        byte[] cells = new byte[Columns * Rows];
        CopyVisibleCells(cells);
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] is < 0x20 or >= 0x7F)
            {
                cells[i] = (byte)' ';
            }
        }

        StringBuilder text = new();
        for (int row = 0; row < Rows; row++)
        {
            _ = text.Append(Encoding.ASCII.GetString(cells, row * Columns, Columns).TrimEnd()).Append('\n');
        }

        return text.ToString().TrimEnd('\n');
    }

    /// <summary>Used when a save state is restored.</summary>
    public void Load(ReadOnlySpan<byte> memory)
    {
        if (memory.Length != MemoryLength)
        {
            throw new ArgumentException("The video memory has 1 KiB.", nameof(memory));
        }

        for (int i = 0; i < MemoryLength; i++)
        {
            _memory[i] = WithSynthesizedBit6(memory[i]);
        }

        FrameVersion++;
    }

    // RESET does not clear the video memory; it only returns to 64 columns.
    public void Reset() => WideCharacters = false;

    public void Advance(long cycles)
    {
    }

    private static byte WithSynthesizedBit6(byte value) => (byte)((value & 0xBF) | ((value & 0xA0) == 0 ? 0x40 : 0));

    private static byte[] CreateBlank()
    {
        byte[] memory = new byte[MemoryLength];
        Array.Fill(memory, (byte)' ');
        return memory;
    }
}
