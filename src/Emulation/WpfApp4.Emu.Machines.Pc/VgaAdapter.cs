using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record VgaAdapterState(EgaAdapterState Ega, byte[] Dac, byte PelMask, byte DacWriteIndex, byte DacReadIndex,
    int DacComponent, bool DacReadMode, bool FontLoaded, bool ColorMonitor);

/// <summary>
/// IBM VGA: planarny adapter EGA (sekwenser, CRTC, grafika, atrybuty, pamięć 4 × 64 KiB) z dodatkami VGA:
/// 256-kolorowy DAC (3C6h–3C9h), tryby 256-kolorowe (13h, Mode X), 480 linii, tekst 9×16/8×16/9×14 renderowany z fontu w płaszczyźnie 2
/// (mapy znaków sekwensera 3, 512 znaków, 9. kolumna, kursor, mruganie, podkreślenie), CGA 04h–06h, split screen (linia porównania CRTC 18h),
/// pixel panning (AC 13h, CRTC 08h, adres startowy), pitch (CRTC 13h), mono/kolorowe dekodowanie portów (3B4h/3BAh albo 3D4h/3DAh),
/// ochrona CRTC (11h bit 7), czasy retrace z rejestrów CRTC (status 3DAh) oraz pełne ścieżki zapisu planarnego również w chain-4.
/// Nie ma: VESA, 132 kolumn, rejestrów rozszerzonych (ATI/Tseng), przerwania pionowego (3C2 bit 7) i ramki/overscanu.
/// </summary>
// perf-todo: T14.21 karta VGA z wpf-app, bez pomiaru przed/po (Release, ta sama metoda). Dostęp do pamięci i portów nie alokuje
// (stackalloc w RenderLine, bufor linii kasowany tylko przy zmianie szerokości); bez pomiaru nie ma `perf-reviewed`. Tylko profile VGA.
public sealed class VgaAdapter : EgaAdapter, IPcDacDisplay, IPcPictureGeometry, IPortMapped
{
    public const int DacEntries = 256;
    private const int MaxGraphicsHeight = 600;
    private const double Vga25MHz = 25_175_000.0;
    private const double Vga28MHz = 28_322_000.0;
    private static readonly int[] FontBases = [0x0000, 0x4000, 0x8000, 0xC000, 0x2000, 0x6000, 0xA000, 0xE000];
    private readonly byte[] _dac = new byte[DacEntries * 3];   // składowe 6-bitowe: R, G, B
    private byte _pelMask = 0xFF;
    private byte _dacWriteIndex;
    private byte _dacReadIndex;
    private int _dacComponent;
    private bool _dacReadMode;
    private bool _fontLoaded;
    private byte[] _beamLine = new byte[1];
    private long _beamVersion = -1;
    private int _beamY = -1;

    public VgaAdapter(Func<byte>? status1 = null) : base(status1) => ResetVga();

    public override string Name => "IBM VGA registers";

    /// <summary>Mono (3B4h/3B5h/3BAh) albo kolor (3D4h/3D5h/3DAh): bit 0 rejestru Miscellaneous Output.</summary>
    IReadOnlyList<PortRange> IPortMapped.Ports => [new(0x3B4, 0x3B5), new(0x3BA, 0x3BA), new(0x3C0, 0x3CF), new(0x3D4, 0x3D5), new(0x3DA, 0x3DA)];

    /// <summary>Monitor kolorowy (bit 4 portu 3C2h, odczyt statusu 0): 1 = kolor, 0 = mono.</summary>
    public bool ColorMonitor { get; set; } = true;

    /// <summary>Płaszczyzna 2 zawiera font (BIOS VGA go ładuje); bez niego tekst idzie starą ścieżką z VGA9.F16.</summary>
    public bool HasPlane2Font => _fontLoaded;

    public new VgaAdapterState CaptureState() => new(base.CaptureState(), (byte[])_dac.Clone(), _pelMask, _dacWriteIndex,
        _dacReadIndex, _dacComponent, _dacReadMode, _fontLoaded, ColorMonitor);

    public static void ValidateState(VgaAdapterState state)
    {
        if (state.Dac.Length != DacEntries * 3 || state.Dac.Any(static value => value > 0x3F) || state.DacComponent is < 0 or > 2)
            throw new InvalidDataException("Stan VGA ma nieprawidłową paletę DAC lub indeks składowej.");
        EgaAdapter.ValidateState(state.Ega);
    }

    public void RestoreState(VgaAdapterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state);
        base.RestoreState(state.Ega);
        state.Dac.CopyTo(_dac, 0);
        _pelMask = state.PelMask;
        _dacWriteIndex = state.DacWriteIndex;
        _dacReadIndex = state.DacReadIndex;
        _dacComponent = state.DacComponent;
        _dacReadMode = state.DacReadMode;
        _fontLoaded = state.FontLoaded;
        ColorMonitor = state.ColorMonitor;
        _beamVersion = -1;
        _beamY = -1;
        MarkChanged();
    }

    private bool ColourPorts => (_miscellaneousOutput & 1) != 0;
    private bool Chain4 => (_sequencer[4] & 0x08) != 0;
    private bool OddEven => (_sequencer[4] & 0x04) == 0 && !Chain4;
    private bool Shift256 => (_graphicsController[5] & 0x40) != 0;
    private bool MemoryEnabled => (_miscellaneousOutput & 2) != 0 && (_sequencer[0] & 3) == 3;
    private bool ScreenBlank => !_videoEnabled || (_sequencer[0] & 3) != 3 || (_sequencer[1] & 0x20) != 0;

    /// <summary>Obraz idzie rastrem: grafika albo tekst z fontem w płaszczyźnie 2.</summary>
    public bool RendersRaster => IsGraphics || _fontLoaded;

    private readonly record struct Geometry(bool Raster, bool Text, int Width, int Height, int Chars, int CharDots, int PixelsPerChar, int LineGroup, int Repeat, int DisplayLines);

    /// <summary>
    /// Geometria obrazu z rejestrów CRTC/sekwensera/grafiki. Szerokość: znaki × punkty na znak (tekst 8 albo 9; grafika 8, w trybie 256 kolorów 4 piksele na znak).
    /// Wysokość: linie obrazu (12h + przepełnienia) / powtórzenie linii (09h bit 7) / grupa linii. Grupa to 1, gdy numer linii wchodzi do adresu (CGA, preset row scan),
    /// a inaczej liczba linii znaku (tryb 13h: 400 linii po 2 daje 200 wierszy).
    /// </summary>
    private Geometry GetGeometry()
    {
        var chars = _crtc[1] + 1;
        var displayLines = _crtc[0x12] + 1 + ((_crtc[7] & 0x02) << 7) + ((_crtc[7] & 0x40) << 3);
        var repeat = (_crtc[9] & 0x80) != 0 ? 2 : 1;
        if (!IsGraphics)
        {
            var dots = (_sequencer[1] & 1) != 0 ? 8 : 9;
            return new Geometry(_fontLoaded, true, chars * dots, Math.Clamp(displayLines / repeat, 1, MaxGraphicsHeight), chars, dots, dots, 1, repeat, displayLines);
        }
        var perChar = Shift256 ? 4 : 8;
        var lineGroup = RowScanInAddress || (_crtc[8] & 0x1F) != 0 ? 1 : (_crtc[9] & 0x1F) + 1;
        return new Geometry(true, false, chars * perChar, Math.Clamp(displayLines / (repeat * lineGroup), 1, MaxGraphicsHeight), chars, 8, perChar, lineGroup, repeat, displayLines);
    }

    /// <summary>Numer linii znaku trafia do adresu (bity CMS0/SRSC rejestru 17h równe 0) tylko w trybach nie-256-kolorowych (CGA 04h–06h).</summary>
    private bool RowScanInAddress => !Shift256 && (_crtc[0x17] & 3) != 3;

    public override int GraphicsWidth => RendersRaster ? GetGeometry().Width : base.GraphicsWidth;

    public override int GraphicsHeight => RendersRaster ? GetGeometry().Height : base.GraphicsHeight;

    /// <summary>Width of the host picture: 640 (320-dot modes doubled).</summary>
    public int PictureWidth => 640;

    /// <summary>
    /// Lines of the host picture. Graphics: the displayed lines of the CRTC (12h + overflow), so 640x480 (12h) and 640x350 (10h) are shown 1:1 and the
    /// 200-line modes (13h, 0Dh, 0Eh, CGA 04h-06h, all double-scanned to 400) twice. Text: 400, the 25 rows of the 8x16 renderer font.
    /// </summary>
    public int PictureHeight
    {
        get
        {
            if (!IsGraphics) return 400;
            var geometry = GetGeometry();
            return Math.Clamp(Math.Max(geometry.DisplayLines, geometry.Height), 200, MaxGraphicsHeight);
        }
    }

    /// <summary>Wersja klatki z fazą kursora i mrugania tekstu (zmienia się co 16 ramek, gdy kursor albo mruganie jest włączone).</summary>
    public override long FrameVersion
    {
        get
        {
            var version = _frameVersion;
            if (!IsGraphics && _fontLoaded && ((_crtc[0x0A] & 0x20) == 0 || (_attributeController[0x10] & 0x08) != 0)) version += FrameNumber() >> 4;
            return version;
        }
    }

    public override void Reset()
    {
        base.Reset();
        ResetVga();
    }

    public override byte In(ushort port)
    {
        switch (port)
        {
            case 0x3C0: return (byte)(_attributeIndex | (_videoEnabled ? 0x20 : 0));
            case 0x3C2: return (byte)(ColorMonitor ? 0x10 : 0x00);
            case 0x3C6: return _pelMask;
            case 0x3C7: return (byte)(_dacReadMode ? 3 : 0);
            case 0x3C8: return _dacWriteIndex;
            case 0x3C9: return ReadDac();
            case 0x3B4 or 0x3B5 or 0x3BA: return ColourPorts ? (byte)0xFF : base.In(port);
            case 0x3D4 or 0x3D5 or 0x3DA: return ColourPorts ? base.In(port) : (byte)0xFF;
            default: return base.In(port);
        }
    }

    public override void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0x3C0:
                if (_attributeDataPhase) value = MaskAttribute(_attributeIndex, value);
                base.Out(port, value);
                break;
            case 0x3C5: base.Out(port, MaskSequencer(_sequencerIndex, value)); break;
            case 0x3CF: base.Out(port, MaskGraphics(_graphicsIndex, value)); break;
            case 0x3C6: _pelMask = value; MarkChanged(); break;
            case 0x3C7: _dacReadIndex = value; _dacComponent = 0; _dacReadMode = true; break;
            case 0x3C8: _dacWriteIndex = value; _dacComponent = 0; _dacReadMode = false; break;
            case 0x3C9: WriteDac(value); break;
            case 0x3B4 or 0x3B5: if (!ColourPorts) WriteCrtc((ushort)(port + 0x20), value); break;
            case 0x3D4 or 0x3D5: if (ColourPorts) WriteCrtc(port, value); break;
            default: base.Out(port, value); break;
        }
    }

    /// <summary>Zapis CRTC po dekodowaniu portów: rejestry 0–7 są chronione bitem 7 rejestru 11h (z wyjątkiem bitu 4 rejestru 7, linia porównania 8).</summary>
    private void WriteCrtc(ushort port, byte value)
    {
        if (port == 0x3D5)
        {
            var index = _crtcIndex;
            if (index <= 7 && (_crtc[0x11] & 0x80) != 0)
            {
                if (index != 7) return;
                value = (byte)((_crtc[7] & ~0x10) | (value & 0x10));
            }
            value = index switch { 0x0A => (byte)(value & 0x3F), 0x0B => (byte)(value & 0x7F), 0x14 => (byte)(value & 0x7F), 0x11 => (byte)(value & 0xBF), _ => value };
        }
        base.Out(ColourPorts ? port : (ushort)(port - 0x20), value);
    }

    private static byte MaskAttribute(byte index, byte value) => index switch
    {
        < 0x10 => (byte)(value & 0x3F),
        0x12 => (byte)(value & 0x3F),
        0x13 or 0x14 => (byte)(value & 0x0F),
        _ => value
    };

    private static byte MaskSequencer(byte index, byte value) => index switch
    {
        1 => (byte)(value & 0x3D),
        2 => (byte)(value & 0x0F),
        3 => (byte)(value & 0x3F),
        4 => (byte)(value & 0x0E),
        _ => value
    };

    private static byte MaskGraphics(byte index, byte value) => index switch
    {
        0 or 1 or 2 or 6 or 7 => (byte)(value & 0x0F),
        3 => (byte)(value & 0x1F),
        4 => (byte)(value & 0x03),
        5 => (byte)(value & 0x7B),
        _ => value
    };

    /// <summary>Plan i przesunięcie w płaszczyźnie z adresu procesora: chain-4 (A0–A1 wybierają płaszczyznę), parzyste/nieparzyste (A0) albo sekwencyjnie.</summary>
    private (int Plane, int Offset, int Allowed) Decode(int host, bool read)
    {
        if (Chain4) return (host & 3, host >> 2, 1 << (host & 3));
        if (OddEven) return ((host & 1) | (read ? _graphicsController[4] & 2 : 0), host >> 1, 0x5 << (host & 1));
        return (_graphicsController[4] & 3, host, 0xF);
    }

    public override byte ReadMemory(uint address)
    {
        if (!TryMapAddress(address, out var host) || !MemoryEnabled) return 0xFF;
        var (plane, offset, _) = Decode(host, true);
        for (var p = 0; p < 4; p++) _latches[p] = _planes[p][offset];
        if ((_graphicsController[5] & 0x08) == 0) return _latches[plane];

        // Tryb odczytu 1: porównanie koloru (GC2) z płaszczyznami uwzględnionymi w GC7.
        var compare = _graphicsController[2];
        var care = _graphicsController[7];
        byte result = 0xFF;
        for (var p = 0; p < 4; p++)
        {
            if ((care & (1 << p)) == 0) continue;
            var expected = (compare & (1 << p)) != 0 ? (byte)0xFF : (byte)0;
            result &= (byte)~(_latches[p] ^ expected);
        }
        return result;
    }

    public override void WriteMemory(uint address, byte value)
    {
        if (!TryMapAddress(address, out var host) || !MemoryEnabled) return;
        var (_, offset, allowed) = Decode(host, false);
        var mode = _graphicsController[5] & 3;
        var rotate = _graphicsController[3] & 7;
        var rotated = (byte)((value >> rotate) | (value << (8 - rotate)));
        var logicalOperation = (_graphicsController[3] >> 3) & 3;
        var bitMask = _graphicsController[8];
        var setReset = _graphicsController[0];
        var enableSetReset = _graphicsController[1];
        for (var plane = 0; plane < 4; plane++)
        {
            if ((_sequencer[2] & allowed & (1 << plane)) == 0) continue;
            byte source;
            var mask = bitMask;
            switch (mode)
            {
                case 1:
                    _planes[plane][offset] = _latches[plane];
                    continue;
                case 2:
                    source = (value & (1 << plane)) != 0 ? (byte)0xFF : (byte)0;
                    break;
                case 3:
                    source = (setReset & (1 << plane)) != 0 ? (byte)0xFF : (byte)0;
                    mask &= rotated;
                    break;
                default:
                    source = (enableSetReset & (1 << plane)) != 0
                        ? (setReset & (1 << plane)) != 0 ? (byte)0xFF : (byte)0
                        : rotated;
                    break;
            }
            source = logicalOperation switch
            {
                1 => (byte)(source & _latches[plane]),
                2 => (byte)(source | _latches[plane]),
                3 => (byte)(source ^ _latches[plane]),
                _ => source
            };
            var result = (byte)((source & mask) | (_latches[plane] & ~mask));
            _planes[plane][offset] = result;
            if (plane == 2 && result != 0) _fontLoaded = true;
            if (!IsGraphics && plane < 2 && offset < _textCells.Length)
            {
                if (plane == 0) _textCells[offset] = result;
                else _textAttributes[offset] = result;
            }
        }
        MarkChanged();
    }

    // ---- czas: pozycja wiązki z zegara bazowego PC ----

    private (long LineDots, long FrameDots, long Dots, int CharDots) Beam()
    {
        var dotHz = ((_miscellaneousOutput >> 2) & 3) == 1 ? Vga28MHz : Vga25MHz;
        var charDots = ((_sequencer[1] & 1) != 0 ? 8 : 9) * ((_sequencer[1] & 8) != 0 ? 2 : 1);
        var dots = (long)(_clock * (dotHz * 3 / 14_318_180.0));
        var lineDots = Math.Max(1, (_crtc[0] + 5) * charDots);
        var totalLines = _crtc[6] + ((_crtc[7] & 1) << 8) + ((_crtc[7] & 0x20) << 4) + 2;
        return (lineDots, lineDots * Math.Max(2, totalLines), dots, charDots);
    }

    /// <summary>Numer ramki od startu (z rejestrów CRTC: 70,09 Hz dla 400 linii przy 25,175 MHz, 59,94 Hz dla 480).</summary>
    private long FrameNumber()
    {
        var (_, frameDots, dots, _) = Beam();
        return dots / frameDots;
    }

    /// <summary>
    /// Status 3DAh/3BAh: bit 0 = wygaszanie (poza obrazem w poziomie lub pionie), bit 3 = synchronizacja pionowa, bity 4–5 = dwa z ośmiu wyjść koloru piksela
    /// pod wiązką wybrane bitami 4–5 rejestru AC 12h. Odczyt zeruje przerzutnik kontrolera atrybutów.
    /// </summary>
    protected override byte ReadStatus1()
    {
        _attributeDataPhase = false;
        if (_crtc[0x12] == 0) return _status1?.Invoke() ?? 0;   // programy CGA: jeszcze nikt nie zaprogramował CRTC VGA
        var (lineDots, frameDots, dots, charDots) = Beam();
        var inFrame = dots % frameDots;
        var line = (int)(inFrame / lineDots);
        var dot = (int)(inFrame % lineDots);
        var geometry = GetGeometry();
        var displayLines = geometry.DisplayLines;
        var displayDots = (_crtc[1] + 1) * charDots;
        var displayEnable = line < displayLines && dot < displayDots;
        var syncStart = _crtc[0x10] + ((_crtc[7] & 0x04) << 6) + ((_crtc[7] & 0x80) << 2);
        var syncLines = ((_crtc[0x11] - syncStart) & 0x0F) is var length and not 0 ? length : 16;
        var status = (byte)((displayEnable ? 0 : 0x01) | (line >= syncStart && line < syncStart + syncLines ? 0x08 : 0));
        if (!displayEnable || !geometry.Raster) return status;

        var pixel = BeamPixel(geometry, line, dot, displayDots);
        var (first, second) = ((_attributeController[0x12] >> 4) & 3) switch { 0 => (2, 0), 1 => (5, 4), 2 => (3, 1), _ => (7, 6) };
        return (byte)(status | (((pixel >> first) & 1) << 4) | (((pixel >> second) & 1) << 5));
    }

    private byte BeamPixel(Geometry geometry, int line, int dot, int displayDots)
    {
        var y = Math.Min(geometry.Height - 1, (int)((long)line * geometry.Height / Math.Max(1, geometry.DisplayLines)));
        var version = FrameVersion;
        if (_beamVersion != version || _beamY != y || _beamLine.Length != geometry.Width)
        {
            if (_beamLine.Length != geometry.Width) _beamLine = new byte[geometry.Width];
            RenderLine(geometry, y, _beamLine, false);
            _beamVersion = version;
            _beamY = y;
        }
        return _beamLine[Math.Min(geometry.Width - 1, (int)((long)dot * geometry.Width / Math.Max(1, displayDots)))];
    }

    // ---- rendering ----

    public override long CopyGraphicsFrameTo(Span<byte> indices)
    {
        var geometry = GetGeometry();
        if (!RendersRaster) geometry = geometry with { Width = base.GraphicsWidth, Height = base.GraphicsHeight };
        if (indices.Length != geometry.Width * geometry.Height)
            throw new ArgumentException("Bufor musi odpowiadać rozdzielczości ustawionej w rejestrach CRTC.", nameof(indices));
        // Wersja przed renderowaniem: wątek emulacji pisze do płaszczyzn równolegle, więc klatka może wyjść „podarta”. Zwrócona wersja
        // musi być starsza niż jakikolwiek zapis w trakcie renderu, żeby widok odświeżył klatkę przy następnym obiegu (inaczej obraz zostaje uszkodzony).
        var version = FrameVersion;
        indices.Clear();
        if (!RendersRaster || ScreenBlank) return version;
        for (var y = 0; y < geometry.Height; y++) RenderLine(geometry, y, indices.Slice(y * geometry.Width, geometry.Width), true);
        return version;
    }

    /// <summary>Jedna linia obrazu (indeksy DAC; maska PEL tylko dla obrazu, nie dla statusu 3DAh).</summary>
    private void RenderLine(Geometry geometry, int y, Span<byte> destination, bool applyPelMask)
    {
        var cellHeight = (_crtc[9] & 0x1F) + 1;
        var compare = _crtc[0x18] | ((_crtc[7] & 0x10) << 4) | ((_crtc[9] & 0x40) << 3);
        var preset = _crtc[8] & 0x1F;
        var h = y * geometry.LineGroup;
        var split = h > compare;
        int hh, ma;
        if (split)
        {
            hh = h - compare - 1;
            ma = 0;
        }
        else
        {
            hh = h + preset;
            ma = (_crtc[0x0C] << 8 | _crtc[0x0D]) + ((_crtc[8] >> 5) & 3);
        }
        ma += (hh / cellHeight) * (_crtc[0x13] * 2);
        var rowScan = hh % cellHeight;

        var pan = _attributeController[0x13] & 0x0F;
        int shift;
        if (split && (_attributeController[0x10] & 0x20) != 0) shift = 0;
        else if (geometry.Text) shift = geometry.CharDots == 9 ? (pan + 1) % 9 : pan & 7;
        else shift = Shift256 ? (pan & 7) >> 1 : pan & 7;

        Span<byte> line = stackalloc byte[(geometry.Chars + 2) * 9];
        if (geometry.Text) FillTextLine(geometry, ma, rowScan, line);
        else FillGraphicsLine(geometry, ma, rowScan, line);
        for (var x = 0; x < geometry.Width; x++)
        {
            var value = line[x + shift];
            destination[x] = applyPelMask ? (byte)(value & _pelMask) : value;
        }
    }

    /// <summary>Indeks DAC koloru 0–15: rejestr palety atrybutów (6 bitów; P5–P4 z 14h przy P54S) plus bity 6–7 z rejestru 14h.</summary>
    private byte PaletteEntry(int color)
    {
        var colorSelect = _attributeController[0x14];
        var value = _attributeController[color & 0x0F] & 0x3F;
        if ((_attributeController[0x10] & 0x80) != 0) value = (value & 0x0F) | ((colorSelect & 0x03) << 4);
        return (byte)(value | ((colorSelect & 0x0C) << 4));
    }

    private void FillGraphicsLine(Geometry geometry, int ma, int rowScan, Span<byte> line)
    {
        Span<byte> palette = stackalloc byte[16];
        var enable = _attributeController[0x12] & 0x0F;
        for (var color = 0; color < 16; color++) palette[color] = PaletteEntry(color & enable);
        var direct = (_attributeController[0x10] & 0x40) != 0;
        var cga = (_graphicsController[5] & 0x20) != 0;
        var rowScanAddress = RowScanInAddress;
        var position = (_crtc[0x17] & 0x40) != 0 ? 13 : 12;
        for (var column = 0; column <= geometry.Chars; column++)
        {
            var address = ma + column;
            if (rowScanAddress)
            {
                if ((_crtc[0x17] & 1) == 0) address = (address & ~(1 << position)) | ((rowScan & 1) << position);
                if ((_crtc[0x17] & 2) == 0) address = (address & ~(2 << position)) | (((rowScan >> 1) & 1) << (position + 1));
            }
            address &= 0xFFFF;
            var at = column * geometry.PixelsPerChar;
            if (Shift256)
            {
                for (var plane = 0; plane < 4; plane++)
                {
                    var value = _planes[plane][address];
                    line[at + plane] = direct ? value : palette[value & 0x0F];
                }
            }
            else if (cga)
            {
                for (var pixel = 0; pixel < 8; pixel++)
                {
                    var bits = (_planes[pixel >> 2][address] >> (6 - 2 * (pixel & 3))) & 3;
                    line[at + pixel] = palette[bits];
                }
            }
            else
            {
                byte p0 = _planes[0][address], p1 = _planes[1][address], p2 = _planes[2][address], p3 = _planes[3][address];
                for (var pixel = 0; pixel < 8; pixel++)
                {
                    var bit = 7 - pixel;
                    var color = ((p0 >> bit) & 1) | (((p1 >> bit) & 1) << 1) | (((p2 >> bit) & 1) << 2) | (((p3 >> bit) & 1) << 3);
                    line[at + pixel] = palette[color];
                }
            }
        }
    }

    private void FillTextLine(Geometry geometry, int ma, int rowScan, Span<byte> line)
    {
        Span<byte> palette = stackalloc byte[16];
        var enable = _attributeController[0x12] & 0x0F;
        for (var color = 0; color < 16; color++) palette[color] = PaletteEntry(color & enable);
        var mapSelect = _sequencer[3];
        var fontA = FontBases[((mapSelect >> 2) & 3) | ((mapSelect >> 3) & 4)];
        var fontB = FontBases[(mapSelect & 3) | ((mapSelect >> 2) & 4)];
        var twoFonts = fontA != fontB;
        var control = _attributeController[0x10];
        var blinkMode = (control & 0x08) != 0;
        var ninthColumn = (control & 0x04) != 0;
        var monoEmulation = (control & 0x02) != 0;
        var frame = FrameNumber();
        var charBlinkedOut = ((frame >> 5) & 1) != 0;
        var cursorPhaseOn = ((frame >> 4) & 1) == 0;
        var cursorVisible = (_crtc[0x0A] & 0x20) == 0 && cursorPhaseOn && rowScan >= (_crtc[0x0A] & 0x1F) && rowScan <= (_crtc[0x0B] & 0x1F);
        var cursorAddress = _crtc[0x0E] << 8 | _crtc[0x0F];
        var underlineRow = _crtc[0x14] & 0x1F;
        for (var column = 0; column <= geometry.Chars; column++)
        {
            var address = (ma + column) & 0xFFFF;
            var character = _planes[0][address];
            var attribute = _planes[1][address];
            var fontBase = twoFonts && (attribute & 8) != 0 ? fontA : fontB;
            var glyph = rowScan < 32 ? _planes[2][(fontBase + character * 32 + rowScan) & 0xFFFF] : (byte)0;
            var foreground = attribute & 0x0F;
            var background = blinkMode ? (attribute >> 4) & 7 : attribute >> 4;
            if (blinkMode && (attribute & 0x80) != 0 && charBlinkedOut) glyph = 0;
            if (monoEmulation && (attribute & 7) == 1 && rowScan == underlineRow) glyph = 0xFF;
            if (cursorVisible && address == cursorAddress) glyph = 0xFF;
            var lineColumn = (ninthColumn && character is >= 0xC0 and <= 0xDF) ? glyph & 1 : 0;
            var at = column * geometry.CharDots;
            for (var dot = 0; dot < geometry.CharDots; dot++)
            {
                var bit = dot < 8 ? (glyph >> (7 - dot)) & 1 : lineColumn;
                line[at + dot] = palette[bit != 0 ? foreground : background];
            }
        }
    }

    public void CopyDacPaletteTo(Span<uint> argb)
    {
        if (argb.Length != DacEntries) throw new ArgumentException("Paleta DAC ma 256 wpisów.", nameof(argb));
        for (var index = 0; index < DacEntries; index++)
        {
            var red = Expand(_dac[index * 3]);
            var green = Expand(_dac[index * 3 + 1]);
            var blue = Expand(_dac[index * 3 + 2]);
            argb[index] = 0xFF000000u | (red << 16) | (green << 8) | blue;
        }
    }

    private void ResetVga()
    {
        _pelMask = 0xFF;
        _dacWriteIndex = 0;
        _dacReadIndex = 0;
        _dacComponent = 0;
        _dacReadMode = false;
        _fontLoaded = false;
        for (var color = 0; color < 16; color++) _attributeController[color] = (byte)color;
        _attributeController[0x12] = 0x0F;
        _miscellaneousOutput = 0x03;   // porty kolorowe, pamięć włączona
        _sequencer[2] = 0x03;          // tekst: płaszczyzny 0 i 1 (font w płaszczyźnie 2 zapisuje dopiero BIOS)
        _graphicsController[7] = 0x0F;
        _graphicsController[8] = 0xFF;
        LoadDefaultDac();
        MarkChanged();
    }

    /// <summary>
    /// Paleta po resecie: 0–15 jak RGBI z brązowym kolorem 6 (2Ah, 15h, 00h), 16–231 sześcian 6×6×6, 232–255 szarości.
    /// To uproszczenie, a nie kopia tablicy BIOS-u VGA; programy zwykle ładują własną paletę.
    /// </summary>
    private void LoadDefaultDac()
    {
        for (var index = 0; index < 16; index++)
        {
            var level = (index & 8) != 0 ? 0x15 : 0;
            var red = ((index & 4) != 0 ? 0x2A : 0) + level;
            var green = ((index & 2) != 0 ? 0x2A : 0) + level;
            var blue = ((index & 1) != 0 ? 0x2A : 0) + level;
            if (index == 6) (red, green, blue) = (0x2A, 0x15, 0x00);
            SetDac(index, red, green, blue);
        }
        for (var index = 16; index < 232; index++)
        {
            var cube = index - 16;
            SetDac(index, CubeLevel(cube / 36), CubeLevel(cube / 6 % 6), CubeLevel(cube % 6));
        }
        for (var index = 232; index < DacEntries; index++)
        {
            var grey = (index - 232) * 63 / 23;
            SetDac(index, grey, grey, grey);
        }
    }

    private static int CubeLevel(int step) => step * 63 / 5;

    private void SetDac(int index, int red, int green, int blue)
    {
        _dac[index * 3] = (byte)red;
        _dac[index * 3 + 1] = (byte)green;
        _dac[index * 3 + 2] = (byte)blue;
    }

    private byte ReadDac()
    {
        var value = _dac[_dacReadIndex * 3 + _dacComponent];
        if (++_dacComponent == 3)
        {
            _dacComponent = 0;
            _dacReadIndex++;
        }
        return value;
    }

    private void WriteDac(byte value)
    {
        _dac[_dacWriteIndex * 3 + _dacComponent] = (byte)(value & 0x3F);
        if (++_dacComponent == 3)
        {
            _dacComponent = 0;
            _dacWriteIndex++;
        }
        MarkChanged();
    }

    /// <summary>6 bitów na składową → 8 bitów (0 → 0, 63 → 255), jak w DAC VGA: v·4 + v/16.</summary>
    private static uint Expand(byte value) => (uint)((value << 2) | (value >> 4));
}
