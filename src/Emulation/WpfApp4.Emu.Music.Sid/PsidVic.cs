using WpfApp4.Emu.Devices;
namespace WpfApp4.Emu.Music.Sid;

/// <summary>
/// Minimalny VIC-II dla odtwarzacza SID: tylko licznik rastra ($D011 bit 7, $D012), przerwanie rastra ($D019/$D01A) i pamięć pozostałych rejestrów.
/// Bez grafiki i bez kradzieży cykli (badline) — to wystarcza, by programy RSID/PSID taktowane rastrem działały we właściwym tempie.
/// </summary>
internal sealed class PsidVic
{
    private readonly byte[] _registers = new byte[0x40];
    private readonly int _linesPerFrame;
    private readonly int _cyclesPerLine;
    private int _lineCycle;
    private int _line;
    private int _compareLine;
    private byte _interruptFlags;
    private byte _interruptMask;

    public PsidVic(SidClock clock) : this(C64RegionTiming.For(clock == SidClock.Ntsc))
    {
    }

    public PsidVic(C64RegionTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        (_linesPerFrame, _cyclesPerLine) = (timing.LinesPerFrame, timing.CyclesPerLine);
        Reset();
    }

    /// <summary>Liczba cykli procesora na klatkę (PAL 19 656, NTSC 17 095).</summary>
    public int CyclesPerFrame => _linesPerFrame * _cyclesPerLine;

    /// <summary>Linia IRQ jest aktywna (zgłoszone i odmaskowane przerwanie).</summary>
    public bool Irq => (_interruptFlags & _interruptMask & 0x0F) != 0;

    /// <summary>Licznik klatek (zwiększany na początku linii 0).</summary>
    public long Frames { get; private set; }

    public void Reset()
    {
        Array.Clear(_registers);
        _lineCycle = 0;
        _line = 0;
        _compareLine = 0x137 % _linesPerFrame; // jak po KERNAL: porównanie z linią 311, przerwanie wyłączone
        _interruptFlags = 0;
        _interruptMask = 0;
        _registers[0x11] = 0x9B;
        _registers[0x12] = 0x37;
        Frames = 0;
    }

    public byte Read(int offset)
    {
        offset &= 0x3F;
        return offset switch
        {
            0x11 => (byte)((_registers[0x11] & 0x7F) | ((_line & 0x100) >> 1)),
            0x12 => (byte)_line,
            0x19 => (byte)(_interruptFlags | 0x70 | (Irq ? 0x80 : 0)),
            0x1A => (byte)(_interruptMask | 0xF0),
            >= 0x2F => 0xFF,
            _ => _registers[offset],
        };
    }

    public void Write(int offset, byte value)
    {
        offset &= 0x3F;
        switch (offset)
        {
            case 0x11:
                _registers[0x11] = value;
                _compareLine = (_compareLine & 0xFF) | ((value & 0x80) << 1);
                break;
            case 0x12:
                _compareLine = (_compareLine & 0x100) | value;
                break;
            case 0x19:
                _interruptFlags &= (byte)~(value & 0x0F);
                break;
            case 0x1A:
                _interruptMask = (byte)(value & 0x0F);
                break;
            default:
                _registers[offset] = value;
                break;
        }
    }

    /// <summary>Przesuwa licznik rastra o <paramref name="cycles"/> cykli; zwraca true, gdy zaczęła się nowa klatka.</summary>
    public bool Advance(int cycles)
    {
        var newFrame = false;
        _lineCycle += cycles;
        while (_lineCycle >= _cyclesPerLine)
        {
            _lineCycle -= _cyclesPerLine;
            if (++_line >= _linesPerFrame)
            {
                _line = 0;
                Frames++;
                newFrame = true;
            }

            if (_line == _compareLine) _interruptFlags |= 0x01;
        }

        return newFrame;
    }
}
