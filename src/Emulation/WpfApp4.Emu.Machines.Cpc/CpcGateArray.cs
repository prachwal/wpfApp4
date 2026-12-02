using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.Cpc;

// perf-reviewed 2026-12-02: CPC 6128 +65%, 317 FPS (commit 80f5d4f, liczba dla całej maszyny).
/// <summary>
/// Gate Array CPC (40007/40010): pióra i kolory, tryb obrazu, nakładki ROM, licznik przerwań (co 52 HSYNC, synchronizacja z VSYNC)
/// i rysowanie obrazu na bieżąco – co 1 µs (jeden znak CRTC = 2 bajty RAM = 16 pikseli) do klatki ARGB 768×272.
/// Z personal-003 (<c>CpcGateArrayChip</c>/<c>CpcGateArrayPalette</c>) wzięte tylko <see cref="VideoAddress"/>, <see cref="DecodeByte"/>
/// i tabela kolorów (przeliczona z ABGR na ARGB); taktowanie i rasteryzacja – nowe, wg docs/emulation/amstrad-cpc.md §3.
/// </summary>
public sealed class CpcGateArray(Crtc6545 crtc, CpcMemory memory)
{
    public const int FrameWidth = 768, FrameHeight = 272;
    private const int BorderPen = 16;
    private const uint Black = 0xFF000000; // wygaszanie (HSYNC/VSYNC) i obszar poza oknem CRTC
    private const int FirstVisibleCharacter = 14, FirstVisibleLine = 36; // licząc od początku HSYNC / VSYNC

    /// <summary>
    /// 32 kody kolorów sprzętowych (5 par duplikatów – 27 barw), ARGB, wartości zmierzone z monitora CTM (personal-003/004).
    /// Duplikaty (kody 1, 17, 9, 16, 8 powtarzają odpowiednio 0, 2, 3, 4, 5) mają w pomiarach różnice 1–3 jednostek; tu są ujednolicone do wartości pierwszego kodu pary.
    /// </summary>
    public static readonly uint[] HardwareColors = MergeDuplicates(
    [
        0xFF6E7D6C, 0xFF6E7D6D, 0xFF00F36C, 0xFFF3F36D, 0xFF00026C, 0xFFF00268, 0xFF007868, 0xFFF37D6C,
        0xFFF30268, 0xFFF3F36C, 0xFFF3F30D, 0xFFFFF3F9, 0xFFF30506, 0xFFF302F4, 0xFFF37D0D, 0xFFFA80F9,
        0xFF000268, 0xFF02F36C, 0xFF02F001, 0xFF0FF3F2, 0xFF000201, 0xFF0C02F4, 0xFF027801, 0xFF0C7BF4,
        0xFF690268, 0xFF71F36C, 0xFF71F504, 0xFF71F3F4, 0xFF6C0201, 0xFF6C02F2, 0xFF6E7B01, 0xFF6E7BF6,
    ]);

    private static uint[] MergeDuplicates(uint[] colors)
    {
        // (kod pierwotny, kod duplikat): biały 0/1, zielony morski 2/17, żółty pastelowy 3/9, niebieski 4/16, purpurowy 5/8
        foreach (var (original, duplicate) in new[] { (0, 1), (2, 17), (3, 9), (4, 16), (5, 8) }) colors[duplicate] = colors[original];
        return colors;
    }

    private readonly byte[] _inks = new byte[17];
    private readonly uint[] _inkArgb = Enumerable.Repeat(HardwareColors[0], 17).ToArray();
    private readonly object _frameGate = new();
    private uint[] _back = BlackFrame();
    private uint[] _front = BlackFrame();
    private int _selectedPen, _requestedMode = 1;
    private bool _hsync, _vsync;
    private int _counter, _vsyncDelay;
    private int _hcc, _line;
    private long _frameVersion;

    public bool Irq { get; private set; }
    public int Mode { get; private set; } = 1;
    public long FrameVersion { get { lock (_frameGate) return _frameVersion; } }

    /// <summary>Licznik linii modułu 52 (6 bitów) – do testów i diagnostyki.</summary>
    public int InterruptCounter => _counter;
    public byte Ink(int pen) => _inks[pen];

    /// <summary>Zapis do Gate Array (port z A15=0, A14=1). Bity 7–6: 00 pióro, 01 kolor, 10 tryb/ROM/licznik, 11 konfiguracja RAM.</summary>
    public void Write(byte value)
    {
        switch (value >> 6)
        {
            case 0:
                _selectedPen = (value & 0x10) != 0 ? BorderPen : value & 0x0F;
                break;
            case 1:
                _inks[_selectedPen] = (byte)(value & 0x1F);
                _inkArgb[_selectedPen] = HardwareColors[value & 0x1F];
                break;
            case 2:
                _requestedMode = value & 3;
                memory.LowerRomEnabled = (value & 0x04) == 0;
                memory.UpperRomEnabled = (value & 0x08) == 0;
                if ((value & 0x10) != 0)
                {
                    _counter = 0;
                    Irq = false;
                }
                break;
            case 3:
                memory.SetRamConfiguration(value & 7);
                break;
        }
    }

    /// <summary>Stan do migawki: pióra, tryb (zatrzaśnięty i żądany), RMR/IRQ, licznik i położenie wiązki. Bufor klatki nie jest zapisywany.</summary>
    public sealed record GateArrayState(byte[] Inks, int SelectedPen, int RequestedMode, int Mode, bool Irq, int Counter, int VsyncDelay, bool Hsync, bool Vsync, int Hcc, int Line);

    public GateArrayState CaptureState() => new((byte[])_inks.Clone(), _selectedPen, _requestedMode, Mode, Irq, _counter, _vsyncDelay, _hsync, _vsync, _hcc, _line);

    public void RestoreState(GateArrayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Inks is null || state.Inks.Length != _inks.Length)
        {
            throw new ArgumentException($"Gate Array snapshot must contain {_inks.Length} ink entries.", nameof(state));
        }

        for (var pen = 0; pen < _inks.Length; pen++)
        {
            _inks[pen] = state.Inks[pen];
            _inkArgb[pen] = HardwareColors[_inks[pen] & 0x1F];
        }

        _selectedPen = Math.Clamp(state.SelectedPen, 0, BorderPen);
        _requestedMode = state.RequestedMode & 3;
        Mode = state.Mode & 3;
        Irq = state.Irq;
        _counter = state.Counter;
        _vsyncDelay = state.VsyncDelay;
        _hsync = state.Hsync;
        _vsync = state.Vsync;
        _hcc = state.Hcc;
        _line = state.Line;
    }

    /// <summary>Potwierdzenie przerwania przez Z80: zdejmuje IRQ i zeruje bit 5 licznika (następne nie wcześniej niż za 32 linie).</summary>
    public void AcknowledgeInterrupt()
    {
        Irq = false;
        _counter &= 0x1F;
    }

    /// <summary>Jedna mikrosekunda: znak CRTC – zbocza synchronizacji, przerwania, 16 pikseli; potem takt CRTC.</summary>
    public void Tick() => Advance(1);

    /// <summary>Wykonuje <paramref name="ticks"/> mikrosekund (1 MHz) w zwartej pętli.</summary>
    public void Advance(int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        for (var t = 0; t < ticks; t++)
        {
            var hsync = crtc.HSync;
            var vsync = crtc.VSync;
            if (vsync && !_vsync)
            {
                _vsyncDelay = 2;
                _line = 0;
                Publish();
            }
            if (hsync && !_hsync)
            {
                _hcc = 0;
                _line++;
                Mode = _requestedMode; // tryb zatrzaskiwany na początku HSYNC
            }
            else if (!hsync && _hsync)
            {
                HsyncEnded();
            }
            _hsync = hsync;
            _vsync = vsync;

            Draw();
            if (_hcc < 1024) _hcc++;
            crtc.Advance(1);
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != FrameWidth * FrameHeight) throw new ArgumentException("Bufor musi mieć rozmiar klatki CPC (768×272).", nameof(argb));
        lock (_frameGate)
        {
            _front.CopyTo(argb);
            return _frameVersion;
        }
    }

    public void Reset()
    {
        Array.Clear(_inks);
        Array.Fill(_inkArgb, HardwareColors[0]);
        _selectedPen = 0;
        _requestedMode = Mode = 1;
        _hsync = _vsync = false;
        _counter = _vsyncDelay = _hcc = _line = 0;
        Irq = false;
        memory.LowerRomEnabled = memory.UpperRomEnabled = true;
        lock (_frameGate)
        {
            Array.Fill(_back, Black);
            Array.Fill(_front, Black);
        }
    }

    /// <summary>Adres bajtu obrazu: MA13–12 → A15–14, RA2–0 → A13–11, MA9–0 → A10–1, A0 = bajt w parze.</summary>
    public static ushort VideoAddress(ushort ma, int rasterAddress, int byteInPair) =>
        (ushort)((((ma & 0x3000) << 2) | ((rasterAddress & 7) << 11) | ((ma & 0x03FF) << 1)) + byteInPair);

    /// <summary>Bajt RAM → numery piór: tryb 0 – 2 piksele (bity 7,3,5,1 / 6,2,4,0), tryb 1 – 4 (bity 7,3 / 6,2 / …), tryb 2 – 8 (MSB pierwszy).</summary>
    public static int DecodeByte(byte value, int mode, Span<byte> pens)
    {
        switch (mode)
        {
            case 1:
                for (var p = 0; p < 4; p++) pens[p] = (byte)(((value >> (7 - p)) & 1) | (((value >> (3 - p)) & 1) << 1));
                return 4;
            case 2:
                for (var p = 0; p < 8; p++) pens[p] = (byte)((value >> (7 - p)) & 1);
                return 8;
            default: // ponytail: tryb 3 (nieudokumentowany, 4 kolory w 160 px) rysowany jak tryb 0
                for (var p = 0; p < 2; p++)
                    pens[p] = (byte)(((value >> (7 - p)) & 1) | (((value >> (3 - p)) & 1) << 1) | (((value >> (5 - p)) & 1) << 2) | (((value >> (1 - p)) & 1) << 3));
                return 2;
        }
    }

    // Opadające zbocze HSYNC: licznik++ (52 → 0 i IRQ); druga linia po początku VSYNC: IRQ, gdy licznik ≥ 32, i zerowanie licznika.
    private void HsyncEnded()
    {
        if (++_counter == 52)
        {
            _counter = 0;
            Irq = true;
        }
        if (_vsyncDelay > 0 && --_vsyncDelay == 0)
        {
            if (_counter >= 32) Irq = true;
            _counter = 0;
        }
    }

    private void Draw()
    {
        var x = (_hcc - FirstVisibleCharacter) * 16;
        var y = _line - FirstVisibleLine;
        if ((uint)x >= FrameWidth || (uint)y >= FrameHeight) return;
        var target = _back.AsSpan(y * FrameWidth + x, 16);
        var inkArgb = _inkArgb.AsSpan(0, 17);
        if (!crtc.DisplayEnable)
        {
            target.Fill(inkArgb[BorderPen]);
            return;
        }

        var ma = crtc.DisplayAddress;
        var ra = crtc.RasterLine;
        var baseAddr = ((ma & 0x3000) << 2) | ((ra & 7) << 11) | ((ma & 0x03FF) << 1);
        var b0 = memory.ReadVideo((ushort)baseAddr);
        var b1 = memory.ReadVideo((ushort)(baseAddr + 1));

        switch (Mode)
        {
            case 1:
            {
                var pens = FramePixelPens[1].AsSpan();
                var o0 = b0 << 3;
                var o1 = b1 << 3;
                var c0 = inkArgb[pens[o0] & 3];
                var c1 = inkArgb[pens[o0 + 2] & 3];
                var c2 = inkArgb[pens[o0 + 4] & 3];
                var c3 = inkArgb[pens[o0 + 6] & 3];
                var c4 = inkArgb[pens[o1] & 3];
                var c5 = inkArgb[pens[o1 + 2] & 3];
                var c6 = inkArgb[pens[o1 + 4] & 3];
                var c7 = inkArgb[pens[o1 + 6] & 3];
                target[15] = c7; target[14] = c7;
                target[13] = c6; target[12] = c6;
                target[11] = c5; target[10] = c5;
                target[9] = c4; target[8] = c4;
                target[7] = c3; target[6] = c3;
                target[5] = c2; target[4] = c2;
                target[3] = c1; target[2] = c1;
                target[1] = c0; target[0] = c0;
                break;
            }
            case 2:
            {
                var c0 = inkArgb[0];
                var c1 = inkArgb[1];
                target[15] = (b1 & 0x01) != 0 ? c1 : c0;
                target[14] = (b1 & 0x02) != 0 ? c1 : c0;
                target[13] = (b1 & 0x04) != 0 ? c1 : c0;
                target[12] = (b1 & 0x08) != 0 ? c1 : c0;
                target[11] = (b1 & 0x10) != 0 ? c1 : c0;
                target[10] = (b1 & 0x20) != 0 ? c1 : c0;
                target[9] = (b1 & 0x40) != 0 ? c1 : c0;
                target[8] = (b1 & 0x80) != 0 ? c1 : c0;
                target[7] = (b0 & 0x01) != 0 ? c1 : c0;
                target[6] = (b0 & 0x02) != 0 ? c1 : c0;
                target[5] = (b0 & 0x04) != 0 ? c1 : c0;
                target[4] = (b0 & 0x08) != 0 ? c1 : c0;
                target[3] = (b0 & 0x10) != 0 ? c1 : c0;
                target[2] = (b0 & 0x20) != 0 ? c1 : c0;
                target[1] = (b0 & 0x40) != 0 ? c1 : c0;
                target[0] = (b0 & 0x80) != 0 ? c1 : c0;
                break;
            }
            default:
            {
                var pens = FramePixelPens[0].AsSpan();
                var o0 = b0 << 3;
                var o1 = b1 << 3;
                var c0 = inkArgb[pens[o0] & 0x0F];
                var c1 = inkArgb[pens[o0 + 4] & 0x0F];
                var c2 = inkArgb[pens[o1] & 0x0F];
                var c3 = inkArgb[pens[o1 + 4] & 0x0F];
                target[15] = c3; target[14] = c3; target[13] = c3; target[12] = c3;
                target[11] = c2; target[10] = c2; target[9] = c2; target[8] = c2;
                target[7] = c1; target[6] = c1; target[5] = c1; target[4] = c1;
                target[3] = c0; target[2] = c0; target[1] = c0; target[0] = c0;
                break;
            }
        }
    }

    // [tryb][bajt * 8 + piksel klatki] = pióro: każdy bajt to 8 pikseli klatki niezależnie od trybu (piksel trybu 0 = 4 px, trybu 1 = 2 px).
    private static readonly byte[][] FramePixelPens = [.. Enumerable.Range(0, 4).Select(BuildFramePixelPens)];

    private static byte[] BuildFramePixelPens(int mode)
    {
        var table = new byte[256 * 8];
        Span<byte> pens = stackalloc byte[8];
        for (var value = 0; value < 256; value++)
        {
            var count = DecodeByte((byte)value, mode, pens);
            for (var x = 0; x < 8; x++) table[value * 8 + x] = pens[x * count / 8];
        }
        return table;
    }

    private static uint[] BlackFrame() => Enumerable.Repeat(Black, FrameWidth * FrameHeight).ToArray();

    private void Publish()
    {
        lock (_frameGate)
        {
            (_front, _back) = (_back, _front);
            _frameVersion++;
        }
        Array.Fill(_back, Black);
    }
}
