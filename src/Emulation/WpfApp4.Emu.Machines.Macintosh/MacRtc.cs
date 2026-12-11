namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacRtcSnapshot(byte[] Pram, uint Seconds, bool WriteProtected);

/// <summary>Serial RTC and parameter RAM used by the original Macintosh 128K through Plus.</summary>
public sealed class MacRtc(int pramBytes)
{
    private enum Transfer { Command, ExtendedAddress, WriteData, ReadData }
    private readonly byte[] _pram = new byte[pramBytes];
    private byte _output;
    private byte _direction;
    private byte _command;
    private byte _shift;
    private int _bits;
    private int _readBit;
    private int _register;
    private Transfer _transfer;
    private bool _enabled;
    private bool _clock;
    private bool _skipFalling;
    private bool _writeProtected = true;
    private bool _extended;
    private uint _seconds;

    public uint Seconds => _seconds;
    public ReadOnlyMemory<byte> Pram => _pram;
    public bool WriteProtected => _writeProtected;
    public byte DataInput => _enabled && _transfer == Transfer.ReadData && (_direction & 1) == 0 && ReadBit() ? (byte)1 : (byte)0;

    public MacRtcSnapshot Capture() => new(_pram.ToArray(), _seconds, _writeProtected);

    public void Restore(MacRtcSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Pram.Length != _pram.Length) throw new ArgumentException("RTC PRAM size does not match profile.", nameof(snapshot));
        snapshot.Pram.CopyTo(_pram, 0);
        _seconds = snapshot.Seconds;
        _writeProtected = snapshot.WriteProtected;
        ResetInterface();
    }

    public void TickSecond() => _seconds++;

    /// <summary>Sets the seconds counter (the clock a real Macintosh keeps on its battery).</summary>
    public void SetSeconds(uint seconds) => _seconds = seconds;

    /// <summary>
    /// The first 20 bytes the Plus ROM writes into an empty parameter RAM (observed from the ROM itself: valid byte $A8, port A/B configuration, alarm,
    /// font, keyboard, speaker and mouse settings). A Macintosh with a working battery holds them; with an empty (invalid) one the ROM also zeroes the clock.
    /// </summary>
    public static ReadOnlySpan<byte> DefaultPram => [0xA8, 0x00, 0x00, 0x00, 0xCC, 0x0A, 0xCC, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x63, 0x00, 0x03, 0x88, 0x00, 0x4C];

    /// <summary>Fits a working battery: valid default parameter RAM, so the ROM keeps the clock instead of resetting it.</summary>
    public void FitBattery(uint seconds)
    {
        DefaultPram.CopyTo(_pram);
        _seconds = seconds;
    }

    /// <summary>Seconds from 1904-01-01 00:00 to a wall-clock time, the unit of the Macintosh clock (the value the System keeps in <c>Time</c>, $020C).</summary>
    public static uint SecondsSince1904(DateTime wallClock) => (uint)Math.Max(0, (wallClock - new DateTime(1904, 1, 1)).TotalSeconds);

    public void UpdatePortB(byte output, byte direction)
    {
        _output = output;
        _direction = direction;
        bool enable = (direction & 0x04) != 0 && (output & 0x04) == 0;
        bool clock = (direction & 0x02) != 0 && (output & 0x02) != 0;
        if (!enable)
        {
            ResetInterface();
            return;
        }
        if (!_enabled)
        {
            _enabled = true;
            _transfer = Transfer.Command;
            _bits = 0;
        }
        if (clock && !_clock) ClockRising();
        else if (!clock && _clock) ClockFalling();
        _clock = clock;
    }

    public void ResetInterface()
    {
        _enabled = false;
        _clock = false;
        _transfer = Transfer.Command;
        _bits = _readBit = 0;
        _shift = _command = 0;
        _skipFalling = false;
    }

    private bool ReadBit()
    {
        byte value = _register switch
        {
            >= 0 and <= 3 => (byte)(_seconds >> (_register * 8)),
            4 or 5 => (byte)0,
            >= 6 => _pram[_register - 6],
            _ => (byte)0xFF
        };
        return (value & (0x80 >> _readBit)) != 0;
    }

    /// <summary>Reads: the next data bit is presented after each falling edge (the falling edge that ends the pulse of the last command bit does not count).</summary>
    private void ClockFalling()
    {
        if (_transfer != Transfer.ReadData) return;
        if (_skipFalling) { _skipFalling = false; return; }
        if (++_readBit == 8) _transfer = Transfer.Command;
    }

    /// <summary>
    /// Writes: the chip takes a data bit on the rising edge of the clock (the 343-0040 latches it there). The Macintosh ROM puts the next bit on the
    /// data line before it lowers the clock, so sampling at the falling edge saw every command one bit late (found by running the Plus ROM).
    /// </summary>
    private void ClockRising()
    {
        if (_transfer == Transfer.ReadData || (_direction & 1) == 0) return;
        _shift = (byte)((_shift << 1) | (_output & 1));
        if (++_bits != 8) return;
        _bits = 0;
        if (_transfer == Transfer.Command)
        {
            _command = _shift;
            _extended = (_command & 0x78) == 0x38;
            _register = _extended ? -1 : Decode(_command);
            _transfer = _extended ? Transfer.ExtendedAddress : (_command & 0x80) != 0 ? Transfer.ReadData : Transfer.WriteData;
            _readBit = 0;
            _skipFalling = _transfer == Transfer.ReadData;
        }
        else if (_transfer == Transfer.ExtendedAddress)
        {
            _register = 6 + ((_command & 0x07) << 5) + ((_shift & 0x7C) >> 2);
            _transfer = (_command & 0x80) != 0 ? Transfer.ReadData : Transfer.WriteData;
            _readBit = 0;
            _skipFalling = _transfer == Transfer.ReadData;
        }
        else
        {
            WriteRegister(_register, _command, _shift);
            _transfer = Transfer.Command;
        }
        _shift = 0;
    }

    private void WriteRegister(int register, byte command, byte value)
    {
        if (register == 4) return; // Test register is write-only; test mode is not used by the machine.
        if (register == 5) { _writeProtected = (value & 0x80) != 0; return; }
        if (_writeProtected && !_extended) return;
        if (register is >= 0 and <= 3)
        {
            uint mask = 0xFFu << (register * 8);
            _seconds = (_seconds & ~mask) | ((uint)value << (register * 8));
        }
        else if (register >= 6 && register < 6 + _pram.Length) _pram[register - 6] = value;
    }

    private int Decode(byte command)
    {
        if ((command & 0x03) != 0x01) return -1;
        return (command & 0x7F) switch
        {
            0x01 => 0, 0x05 => 1, 0x09 => 2, 0x0D => 3,
            0x31 => 4,
            _ when (command & 0x73) == 0x11 => (command >> 2) & 3, // the second set of seconds registers ($91-$9D): the ROM reads both sets and compares them
            _ when (command & 0x7C) == 0x34 && (_pram.Length == 256 || command == 0x35) => 5,
            _ when (command & 0x41) == 0x41 => 6 + ((command >> 2) & 0x0F),
            _ when (command & 0x73) == 0x21 => 6 + 16 + ((command >> 2) & 0x03),
            _ => -1
        };
    }
}
