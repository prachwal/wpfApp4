namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Thunderclock Plus / TimeMaster II compatible real-time clock card for slot 5.</summary>
public sealed class Apple2ClockCard : IApple2ExpansionCard
{
    public const int Slot = 5;
    public const int RomLength = 4 * 1024;
    private readonly Func<DateTime> _timeSource;
    private readonly byte[]? _rom;
    private readonly byte[] _nibbles = new byte[10];
    private int _bitIndex;
    private bool _lastClock;
    private bool _lastStrobe;

    public Apple2ClockCard(byte[]? rom = null, Func<DateTime>? timeSource = null)
    {
        if (rom is not null && rom.Length is not (RomLength or 2 * 1024))
            throw new ArgumentException("Clock card firmware must be 2 KiB or 4 KiB.", nameof(rom));
        _rom = rom?.ToArray();
        _timeSource = timeSource ?? (() => DateTime.Now);
        LatchTime();
    }

    public string Name => "Thunderclock Plus / TimeMaster RTC (slot 5)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;

    public byte ReadIo(uint offset)
    {
        if ((offset & 0x0F) != 0) return 0xFF;
        int nibble = _bitIndex >> 2;
        if ((uint)nibble >= (uint)_nibbles.Length) return 0x00;
        int bit = _bitIndex & 3;
        return (_nibbles[nibble] & (1 << bit)) != 0 ? (byte)0x80 : (byte)0x00;
    }

    public void WriteIo(uint offset, byte value)
    {
        if ((offset & 0x0F) != 0) return;
        bool strobe = (value & 0x04) != 0;
        bool clock = (value & 0x02) != 0;
        if (strobe && !_lastStrobe)
        {
            LatchTime();
            _bitIndex = 0;
        }
        else if (clock && !_lastClock)
        {
            if (_bitIndex < _nibbles.Length * 4) _bitIndex++;
        }
        _lastStrobe = strobe;
        _lastClock = clock;
    }

    public byte ReadRom(uint offset) => _rom is null
        ? (byte)0xFF
        : _rom.Length == RomLength ? _rom[0x800 + (offset & 0xFF)] : _rom[offset & 0xFF];

    public byte ReadExpansionRom(uint offset) => _rom is null
        ? (byte)0xFF
        : _rom.Length == RomLength ? _rom[0x800 + (offset & 0x7FF)] : _rom[offset & 0x7FF];

    public void WriteExpansion(uint offset, byte value) { }

    public void Reset()
    {
        _bitIndex = 0;
        _lastClock = false;
        _lastStrobe = false;
        LatchTime();
    }

    public void Advance(long cycles) { }

    private void LatchTime()
    {
        DateTime now = _timeSource();
        _nibbles[0] = (byte)(now.Month % 10);
        _nibbles[1] = (byte)(now.Month / 10);
        _nibbles[2] = (byte)now.DayOfWeek;
        _nibbles[3] = (byte)(now.Day % 10);
        _nibbles[4] = (byte)(now.Day / 10);
        _nibbles[5] = (byte)(now.Hour % 10);
        _nibbles[6] = (byte)(now.Hour / 10);
        _nibbles[7] = (byte)(now.Minute % 10);
        _nibbles[8] = (byte)(now.Minute / 10);
        _nibbles[9] = (byte)(now.Second % 10);
    }
}
