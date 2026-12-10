namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>
/// MOS 7360/8360 TED (Commodore 16 / 116 / Plus/4): 64 rejestry $FF00-$FF3F, trzy liczniki, przerwanie rastra, wideo (tekst, ECM, multicolor, bitmapa)
/// rysowane linia po linii (efekty rastrowe dzialaja), dwa glosy dzwieku. Zegar: 57 cykli CPU na linie, 312 (PAL) / 262 (NTSC) linii.
/// Rozmieszczenie rejestrow wg dokumentacji TED; wzorzec: cpu-vibe-001 / personal-005 (poprawione: RSEL/CSEL, FF1C/FF1E, wartosci FF09/FF0A).
/// </summary>
public sealed class Ted7360
{
    public const int CyclesPerLine = 57;
    public const int BorderLeft = 32, BorderTop = 32;
    public const int CanvasWidth = 384, CanvasHeight = 264;
    public const int PalClockHz = 886_724, NtscClockHz = 894_886;
    private const int FirstTextLine = 4;

    private readonly Func<int, bool, byte> _fetch; // (adres, z ROM) -> bajt; ROM tylko dla zestawu znakow/bitmapy
    private readonly byte[] _reg = new byte[0x40];
    private readonly uint[] _canvas = new uint[CanvasWidth * CanvasHeight];
    private readonly bool _pal;
    private int _line, _lineCycle;
    private long _frames;
    private ushort _t1, _t1Latch, _t2 = 0xFFFF, _t3 = 0xFFFF;
    private bool _t1Run, _t2Run, _t3Run;
    private byte _status;

    // dzwiek
    private readonly Queue<short> _ring = [];
    private readonly object _ringGate = new();
    private double _sampleAccumulator, _phase1, _phase2;
    private byte _lfsr = 0xFF;
    private bool _noiseBit;
    private short _lastSample;

    public Ted7360(Func<int, bool, byte> fetch, bool pal, int sampleRate = 44_100)
    {
        _fetch = fetch;
        _pal = pal;
        SampleRate = sampleRate;
        Reset();
    }

    public bool Pal => _pal;
    public int ClockHz => _pal ? PalClockHz : NtscClockHz;
    public int TotalLines => _pal ? 312 : 262;
    public int SampleRate { get; }
    public int RasterLine => _line;
    public long Frames => _frames;
    public ReadOnlySpan<uint> Canvas => _canvas;

    public Ted7360State CaptureState()
    {
        lock (_ringGate)
            return new Ted7360State(Ted7360State.CurrentVersion, _pal, SampleRate, (byte[])_reg.Clone(), (uint[])_canvas.Clone(),
                _line, _lineCycle, _frames, _t1, _t1Latch, _t2, _t3, _t1Run, _t2Run, _t3Run, _status, RomSelected,
                _ring.ToArray(), _sampleAccumulator, _phase1, _phase2, _lfsr, _noiseBit, _lastSample);
    }

    public void RestoreState(Ted7360State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != Ted7360State.CurrentVersion || state.Pal != _pal || state.SampleRate != SampleRate
            || state.Registers.Length != _reg.Length || state.Canvas.Length != _canvas.Length
            || state.Line < 0 || state.Line >= TotalLines || state.LineCycle < 0 || state.LineCycle >= CyclesPerLine
            || state.Frames < 0 || state.AudioQueue.Length > 16384 || !double.IsFinite(state.SampleAccumulator)
            || state.SampleAccumulator < 0 || state.SampleAccumulator >= ClockHz
            || !double.IsFinite(state.Phase1) || state.Phase1 is < 0 or >= 1
            || !double.IsFinite(state.Phase2) || state.Phase2 is < 0 or >= 1)
            throw new ArgumentException("Nieprawidlowy stan TED lub niezgodna konfiguracja.", nameof(state));
        state.Registers.CopyTo(_reg, 0); state.Canvas.CopyTo(_canvas, 0);
        _line = state.Line; _lineCycle = state.LineCycle; _frames = state.Frames;
        _t1 = state.T1; _t1Latch = state.T1Latch; _t2 = state.T2; _t3 = state.T3;
        _t1Run = state.T1Run; _t2Run = state.T2Run; _t3Run = state.T3Run;
        _status = state.Status; RomSelected = state.RomSelected; _sampleAccumulator = state.SampleAccumulator;
        _phase1 = state.Phase1; _phase2 = state.Phase2; _lfsr = state.Lfsr; _noiseBit = state.NoiseBit; _lastSample = state.LastSample;
        lock (_ringGate) { _ring.Clear(); foreach (var sample in state.AudioQueue) _ring.Enqueue(sample); }
    }

    /// <summary>true = wybrany ROM ($FF3E), false = RAM ($FF3F): bit 0 rejestru $FF13 odczytuje ten stan.</summary>
    public bool RomSelected { get; set; } = true;

    /// <summary>Linia IRQ (stan rejestru statusu &amp; maska).</summary>
    public bool Irq => (_status & _reg[0x0A] & 0x5A) != 0;

    /// <summary>Zla linia: na poczatku kazdego rzedu znakow (przy wlaczonym ekranie) TED zabiera procesorowi ok. 40 cykli.</summary>
    public bool CpuStalled
    {
        get
        {
            if ((_reg[0x06] & 0x10) == 0 || _lineCycle < 3 || _lineCycle >= 43) return false;
            var textLine = _line - (FirstTextLine - 3 + (_reg[0x06] & 7));
            return textLine is >= 0 and < 200 && (textLine & 7) == 0;
        }
    }

    /// <summary>
    /// Podwojny zegar procesora: gdy bit 1 $FF13 = 0, a ekran jest wygaszony (DEN = 0) albo trwa linia poza oknem znakow, procesor dostaje 2 cykle na cykl TED
    /// (KERNAL gasi ekran na czas operacji kasetowych, a jego kalibracja impulsow zaklada ten podwojny zegar); w liniach znakow podwojny zegar dziala tylko w ramce poziomej.
    /// </summary>
    public bool DoubleClock
    {
        get
        {
            if ((_reg[0x13] & 2) != 0) return false;
            if ((_reg[0x06] & 0x10) == 0) return true;
            if (_line < FirstTextLine || _line >= FirstTextLine + 200) return true;
            return _lineCycle < 5 || _lineCycle >= 47; // w obszarze ekranu (ok. 40 cykli znakow) zegar jest pojedynczy, w ramce poziomej podwojny
        }
    }

    public byte Peek(int offset) => _reg[offset & 0x3F];

    public int ScreenMatrix => (_reg[0x14] & 0xF8) << 8;

    public void Reset()
    {
        Array.Clear(_reg);
        _reg[0x06] = 0x1B; _reg[0x07] = _pal ? (byte)0x08 : (byte)0x48; _reg[0x12] = 0xC4; _reg[0x13] = 0xD1; _reg[0x14] = 0x0F; _reg[0x15] = 0x01; _reg[0x19] = 0x6E;
        _reg[0x11] = 0x00;
        _t1 = _t1Latch = 0; _t2 = _t3 = 0xFFFF; _t1Run = _t2Run = _t3Run = false;
        _status = 0; _line = 0; _lineCycle = 0; _lfsr = 0xFF;
        Array.Fill(_canvas, 0xFF000000u);
    }

    public byte Read(ushort address)
    {
        var offset = address & 0x3F;
        switch (offset)
        {
            case 0x00: return (byte)_t1;
            case 0x01: return (byte)(_t1 >> 8);
            case 0x02: return (byte)_t2;
            case 0x03: return (byte)(_t2 >> 8);
            case 0x04: return (byte)_t3;
            case 0x05: return (byte)(_t3 >> 8);
            case 0x09: return (byte)(_status | (Irq ? 0x80 : 0) | 0x21);
            case 0x0A: return (byte)(_reg[offset] | 0xA0);
            case 0x0B: return _reg[offset];
            case 0x12: return (byte)(_reg[offset] | 0xC0);
            case 0x13: return (byte)((_reg[offset] & 0xFE) | (RomSelected ? 1 : 0));
            case 0x14: return (byte)(_reg[offset] | 0x07);
            case 0x1A: return (byte)(_reg[offset] | 0xFC);
            case 0x1B: return _reg[offset];
            case 0x1C: return (byte)(0xFE | ((_line >> 8) & 1));
            case 0x1D: return (byte)_line;
            case 0x1E: return (byte)(_lineCycle * 4);
            case 0x1F: return (byte)(_reg[offset] | 0x80);
            case >= 0x15 and <= 0x19: return (byte)(_reg[offset] | 0x80);
            case 0x0C: return (byte)(_reg[offset] | 0xFC);
            case 0x3E or 0x3F: return 0xFF;
            default: return _reg[offset];
        }
    }

    public void Write(ushort address, byte value)
    {
        var offset = address & 0x3F;
        switch (offset)
        {
            case 0x00: _t1Latch = (ushort)((_t1Latch & 0xFF00) | value); _t1Run = false; _reg[offset] = value; return;
            case 0x01: _t1Latch = (ushort)((_t1Latch & 0x00FF) | (value << 8)); _t1 = _t1Latch; _t1Run = true; _reg[offset] = value; return;
            case 0x02: _t2 = (ushort)((_t2 & 0xFF00) | value); _t2Run = false; return;
            case 0x03: _t2 = (ushort)((_t2 & 0x00FF) | (value << 8)); _t2Run = true; return;
            case 0x04: _t3 = (ushort)((_t3 & 0xFF00) | value); _t3Run = false; return;
            case 0x05: _t3 = (ushort)((_t3 & 0x00FF) | (value << 8)); _t3Run = true; return;
            case 0x09: _status &= (byte)~(value & 0x5A); return;
            case 0x0A: _reg[offset] = value; return;
            case 0x1C: return;
            case 0x1D: return;
            case 0x3E or 0x3F: return; // przelaczanie ROM/RAM obsluguje magistrala
            default: _reg[offset] = value; return;
        }
    }

    /// <summary>Taktuje uklad o <paramref name="cycles"/> cykli procesora; zwraca true, gdy ukonczono klatke.</summary>
    public bool Advance(long cycles)
    {
        var frameDone = false;
        for (long i = 0; i < cycles; i++)
        {
            if (_t1Run && --_t1 == 0xFFFF) { _t1 = _t1Latch; _status |= 0x08; }
            if (_t2Run && --_t2 == 0xFFFF) { _status |= 0x10; }
            if (_t3Run && --_t3 == 0xFFFF) { _status |= 0x40; }
            if (++_lineCycle < CyclesPerLine) continue;
            _lineCycle = 0;
            RenderLine(_line);
            if (++_line >= TotalLines) { _line = 0; _frames++; frameDone = true; }
            var compare = _reg[0x0B] | ((_reg[0x0A] & 1) << 8);
            if (_line == compare) _status |= 0x02;
        }
        SynthesizeSamples(cycles);
        return frameDone;
    }

    // ---------------------------------------------------------------- wideo
    private static int ToCanvasY(int line, int total)
    {
        var y = (line - FirstTextLine + BorderTop) % total;
        if (y < 0) y += total;
        return y;
    }

    private void RenderLine(int line)
    {
        var y = ToCanvasY(line, TotalLines);
        if (y >= CanvasHeight) return;
        var row = _canvas.AsSpan(y * CanvasWidth, CanvasWidth);
        var border = ToArgb(_reg[0x19]);
        row.Fill(border);

        var cr1 = _reg[0x06];
        var cr2 = _reg[0x07];
        if ((cr1 & 0x10) == 0) return;                                   // DEN = 0: ekran wygaszony
        var rows25 = (cr1 & 0x08) != 0;
        var yscroll = cr1 & 7;
        var textLine = line - (FirstTextLine - 3 + yscroll);
        var top = rows25 ? 0 : 4;
        var bottom = rows25 ? 200 : 196;
        if (textLine < top || textLine >= bottom) return;

        var matrixRow = textLine >> 3;
        var glyphLine = textLine & 7;
        var ecm = (cr1 & 0x40) != 0;
        var bmm = (cr1 & 0x20) != 0;
        var mcm = (cr2 & 0x10) != 0;
        var reverseOff = (cr2 & 0x80) != 0;
        var matrix = ScreenMatrix;
        var charBase = (_reg[0x13] & 0xFC) << 8;
        var charRom = (_reg[0x12] & 0x04) != 0;
        var bitmapBase = (_reg[0x12] & 0x38) << 10;
        var cursor = ((_reg[0x0C] & 3) << 8) | _reg[0x0D];
        var phase = (_frames >> 4) & 1;
        var cursorOn = phase == 1;
        var flashOn = ((_frames >> 5) & 1) == 1;
        var bg0 = _reg[0x15] & 0x7F;

        Span<uint> pixels = stackalloc uint[320 + 8];
        for (var col = 0; col < 40; col++)
        {
            var offset = (matrixRow * 40) + col;
            var attr = _fetch(matrix + offset, false);
            var code = _fetch(matrix + 0x400 + offset, false);
            var cell = pixels.Slice(col * 8, 8);
            if (bmm)
            {
                var bits = _fetch(bitmapBase + (offset * 8) + glyphLine, charRom);
                if (mcm)
                {
                    Span<int> colors = [bg0, code & 0x7F, attr & 0x7F, _reg[0x16] & 0x7F];
                    for (var pair = 0; pair < 4; pair++)
                    {
                        var color = ToArgb((byte)colors[(bits >> (6 - (pair * 2))) & 3]);
                        cell[pair * 2] = color; cell[(pair * 2) + 1] = color;
                    }
                }
                else
                {
                    var fg = ToArgb((byte)(attr & 0x7F));
                    var bg = ToArgb((byte)(code & 0x7F));
                    for (var bit = 0; bit < 8; bit++) cell[bit] = (bits & (0x80 >> bit)) != 0 ? fg : bg;
                }
                continue;
            }

            var glyphIndex = code;
            var invert = false;
            var background = bg0;
            if (ecm)
            {
                glyphIndex = (byte)(code & 0x3F);
                background = _reg[0x15 + ((code >> 6) & 3)] & 0x7F;
            }
            else if (!reverseOff)
            {
                invert = (code & 0x80) != 0;
                glyphIndex = (byte)(code & 0x7F);
            }
            if ((attr & 0x80) != 0 && flashOn) invert = !invert;
            if (offset == cursor && cursorOn) invert = !invert;
            var glyph = _fetch(charBase + (glyphIndex * 8) + glyphLine, charRom);
            var foreground = attr & 0x7F;
            if (mcm)
            {
                Span<int> colors = [background, _reg[0x16] & 0x7F, _reg[0x17] & 0x7F, foreground];
                for (var pair = 0; pair < 4; pair++)
                {
                    var color = ToArgb((byte)colors[(glyph >> (6 - (pair * 2))) & 3]);
                    cell[pair * 2] = color; cell[(pair * 2) + 1] = color;
                }
            }
            else
            {
                if (invert) glyph = (byte)~glyph;
                var fg = ToArgb((byte)foreground);
                var bg = ToArgb((byte)background);
                for (var bit = 0; bit < 8; bit++) cell[bit] = (glyph & (0x80 >> bit)) != 0 ? fg : bg;
            }
        }

        var xscroll = cr2 & 7;
        var columns40 = (cr2 & 0x08) != 0;
        var left = columns40 ? 0 : 8;
        var right = columns40 ? 320 : 312;
        for (var x = left; x < right; x++)
        {
            var source = x - xscroll;
            row[BorderLeft + x] = source >= 0 ? pixels[source] : _canvas[(y * CanvasWidth) + BorderLeft + x];
        }
    }

    // ---------------------------------------------------------------- dzwiek
    // Barwy 0-15 wg tabeli kolorow Plus/4 (instrukcja uzytkownika, polecenie COLOR 1-16): czarny, bialy, czerwony, cyjan, fioletowy, zielony, niebieski, zolty,
    // pomaranczowy, brazowy, zolto-zielony, rozowy, niebiesko-zielony, jasnoniebieski, ciemnoniebieski, jasnozielony. RGB sa przyblizone (TED daje sygnal YPbPr),
    // dobrane tak, by 15 barw x 8 jasnosci + czern dalo 121 roznych kolorow, jak w ukladzie.
    private static readonly (byte R, byte G, byte B)[] Chroma =
    [
        (0, 0, 0), (255, 255, 255), (160, 32, 32), (80, 192, 224), (192, 64, 192), (48, 192, 48), (32, 32, 160), (224, 224, 64),
        (192, 96, 32), (112, 72, 24), (176, 208, 48), (224, 112, 168), (64, 208, 160), (112, 160, 240), (64, 64, 200), (120, 224, 96),
    ];

    private static readonly uint[] Palette = BuildPalette();

    private static uint[] BuildPalette()
    {
        var table = new uint[128];
        for (var index = 0; index < 128; index++)
        {
            var luma = (index >> 4) & 7;
            var (r, g, b) = Chroma[index & 15];
            if (r == 0 && g == 0 && b == 0) { table[index] = 0xFF000000; continue; }
            // luma 0..7: 7 = pelna jasnosc koloru, 0 = czern; lekko podniesiony dolny zakres, zeby ciemne odcienie byly odroznialne
            var scale = (0.12 + (0.88 * luma / 7.0));
            table[index] = 0xFF000000 | ((uint)(r * scale) << 16) | ((uint)(g * scale) << 8) | (uint)(b * scale);
        }
        return table;
    }

    public static uint ToArgb(byte chromaLuma) => Palette[chromaLuma & 0x7F];

    private double Voice1Frequency => Frequency(_reg[0x0E] | ((_reg[0x12] & 3) << 8));

    private double Voice2Frequency => Frequency(_reg[0x0F] | ((_reg[0x10] & 3) << 8));

    // f = (zegar podwojny / 16) / (1024 - n); zegar podwojny TED = 2 * zegar CPU (wolny)
    private double Frequency(int n) => ClockHz * 2.0 / 16.0 / (1024 - n);

    private void SynthesizeSamples(long cycles)
    {
        _sampleAccumulator += (double)cycles * SampleRate;
        while (_sampleAccumulator >= ClockHz)
        {
            _sampleAccumulator -= ClockHz;
            Push(RenderSample());
        }
    }

    private short RenderSample()
    {
        var control = _reg[0x11];
        var volume = Math.Min(control & 0x0F, 8) / 8.0;
        var dt = 1.0 / SampleRate;
        if ((control & 0x80) != 0) return (short)(volume * 12000); // tryb cyfrowy: staly poziom = glosnosc
        var sum = 0.0;
        var voices = 0;
        if ((control & 0x10) != 0)
        {
            _phase1 = (_phase1 + (Voice1Frequency * dt)) % 1.0;
            sum += _phase1 < 0.5 ? 1 : -1;
            voices++;
        }
        if ((control & 0x20) != 0)
        {
            var before = _phase2;
            _phase2 = (_phase2 + (Voice2Frequency * dt)) % 1.0;
            if ((control & 0x40) != 0)
            {
                if (_phase2 < before) { var bit = ((_lfsr >> 7) ^ (_lfsr >> 5) ^ (_lfsr >> 4) ^ (_lfsr >> 3)) & 1; _lfsr = (byte)((_lfsr << 1) | bit); _noiseBit = (_lfsr & 1) != 0; }
                sum += _noiseBit ? 1 : -1;
            }
            else sum += _phase2 < 0.5 ? 1 : -1;
            voices++;
        }
        return voices == 0 ? (short)0 : (short)(sum / voices * volume * 9000);
    }

    private void Push(short sample)
    {
        lock (_ringGate)
        {
            if (_ring.Count >= 16384) _ring.Dequeue();
            _ring.Enqueue(sample);
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int copied = 0;
        lock (_ringGate)
        {
            while (copied < destination.Length && _ring.Count > 0) destination[copied++] = _lastSample = _ring.Dequeue();
        }
        destination[copied..].Fill(_lastSample);
        return copied;
    }
}
