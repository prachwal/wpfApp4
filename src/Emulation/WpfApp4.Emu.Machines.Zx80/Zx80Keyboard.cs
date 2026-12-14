using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// ZX80 keyboard: 8 rows × 5 columns, same row/column convention as the ZX Spectrum ULA (both
/// descend from the same Sinclair matrix design) — a row is selected by driving its address line
/// low (bit clear in the port's high byte), a pressed key pulls its column bit low, unused column
/// bits (5-7) read high. Ported 1:1 from the source machine.
/// </summary>
public sealed class Zx80Keyboard : IDevice
{
    public const int RowCount = 8;
    public const int ColumnCount = 5;

    private readonly byte[] _keyRows = new byte[RowCount];

    public Zx80Keyboard() => Reset();

    public string Name => "ZX80 keyboard";

    /// <summary>Column bits of every row selected by <paramref name="activeRowMask"/> (active-low
    /// row select): 1 = released, 0 = pressed, exactly as the hardware line sits.</summary>
    public byte ReadColumns(byte activeRowMask)
    {
        byte columns = 0x1F;
        for (int row = 0; row < RowCount; row++)
        {
            if ((activeRowMask & (1 << row)) == 0)
            {
                columns &= _keyRows[row];
            }
        }

        return columns;
    }

    public void SetKey(int row, int column, bool pressed)
    {
        if ((uint)row >= RowCount || (uint)column >= ColumnCount)
        {
            throw new ArgumentOutOfRangeException(row >= RowCount ? nameof(row) : nameof(column));
        }

        byte mask = (byte)(1 << column);
        if (pressed)
        {
            _keyRows[row] &= (byte)~mask;
        }
        else
        {
            _keyRows[row] |= mask;
        }
    }

    public void Reset() => Array.Fill(_keyRows, (byte)0x1F);

    public void Advance(long cycles)
    {
        // A static matrix: nothing to advance.
    }

    public byte[] CaptureState() => (byte[])_keyRows.Clone();

    public void RestoreState(ReadOnlySpan<byte> rows)
    {
        if (rows.Length != RowCount)
        {
            throw new ArgumentException("Expected 8 ZX80 keyboard rows.", nameof(rows));
        }

        rows.CopyTo(_keyRows);
    }
}
