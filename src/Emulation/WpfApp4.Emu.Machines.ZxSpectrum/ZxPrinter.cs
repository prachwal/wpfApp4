namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Time-driven ZX Printer interface and its captured 256-dot scan lines.</summary>
public sealed class ZxPrinter : WpfApp4.Emu.Abstractions.IDevice
{
    public const int Width = 256;
    public const int PageRows = 528; // 66 text lines, eight dot rows each
    private const int BytesPerRow = Width / 8;
    private const int MaxRows = 10_000;
    private const long FullSpeedPulseCycles = 210; // ~60 us at 3.5 MHz
    private readonly List<byte[]> _rows = [];
    private readonly byte[] _currentRow = new byte[BytesPerRow];
    private long _pulseRemainder;
    private int _dotInRow;
    private long _motorPhase;
    private bool _motorRunning;
    private bool _slow;
    private bool _encoderLatched;
    private bool _paperLatched;

    public string Name => "Sinclair ZX Printer";

    public int RowCount => _rows.Count;

    public int DotCount => checked((_rows.Count * Width) + _dotInRow);

    public bool Overflowed { get; private set; }

    /// <summary>Returns true for the printer's A2-low port decode, and false for ports it does not select.</summary>
    public bool TryRead(ushort port, out byte value)
    {
        if ((port & 0x0004) != 0)
        {
            value = 0xFF;
            return false;
        }

        value = (byte)(0x3E | (_encoderLatched ? 0x01 : 0) | (_paperLatched ? 0x80 : 0));
        return true;
    }

    public bool TryWrite(ushort port, byte value)
    {
        if ((port & 0x0004) != 0)
        {
            return false;
        }

        _motorRunning = (value & 0x04) == 0;
        _slow = (value & 0x02) != 0;
        bool stylusPowered = (value & 0x80) != 0;

        if (_encoderLatched && _dotInRow < Width)
        {
            if (stylusPowered) _currentRow[_dotInRow >> 3] |= (byte)(0x80 >> (_dotInRow & 7));
            _dotInRow++;
            if (_dotInRow == Width)
            {
                if (_rows.Count < MaxRows) _rows.Add((byte[])_currentRow.Clone());
                else Overflowed = true;
                Array.Clear(_currentRow);
                _dotInRow = 0;
            }
        }

        _encoderLatched = false;
        _paperLatched = false;
        return true;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_motorRunning || cycles == 0) return;

        long speed = _slow ? 2 : 1;
        long contactCycles = 3_500_000L * 32 / 1000 * speed;
        long revolutionCycles = 3_500_000L * 48 / 1000 * speed;
        _motorPhase = (_motorPhase + cycles) % revolutionCycles;
        if (_motorPhase < contactCycles) _paperLatched = true;

        _pulseRemainder += cycles;
        long period = FullSpeedPulseCycles * (_slow ? 2 : 1);
        while (_pulseRemainder >= period)
        {
            _pulseRemainder -= period;
            _encoderLatched = true;
        }
    }

    public IReadOnlyList<byte[]> GetRows()
    {
        List<byte[]> rows = _rows.Select(static row => (byte[])row.Clone()).ToList();
        if (_dotInRow > 0) rows.Add((byte[])_currentRow.Clone());
        return rows;
    }

    public byte[] RawPbm()
    {
        IReadOnlyList<byte[]> rows = GetRows();
        using var output = new MemoryStream();
        byte[] header = System.Text.Encoding.ASCII.GetBytes($"P4\n{Width} {rows.Count}\n");
        output.Write(header);
        foreach (byte[] row in rows) output.Write(row);
        return output.ToArray();
    }

    public void Clear()
    {
        _rows.Clear();
        Array.Clear(_currentRow);
        _dotInRow = 0;
        Overflowed = false;
    }

    public void Reset()
    {
        _motorRunning = false;
        _slow = false;
        _encoderLatched = false;
        _paperLatched = false;
        _pulseRemainder = 0;
        _motorPhase = 0;
        Array.Clear(_currentRow);
        _dotInRow = 0;
    }
}
