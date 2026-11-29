using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Vic6560;

/// <summary>Wariant układu VIC-I: 6560 (NTSC) albo 6561 (PAL).</summary>
public enum Vic6560Standard
{
    Ntsc,
    Pal,
}

/// <summary>
/// MOS 6560/6561 VIC-I (Commodore VIC-20): 16 rejestrów ($9000-$900F), licznik rastra taktowany zegarem CPU,
/// trzy głosy prostokątne + szum z głośnością (strumień PCM 16-bit mono) oraz tekstowy render ekranu do <see cref="FrameBuffer"/>.
/// Rdzeń (rejestry, raster liczony cyklami, PAL/NTSC, audio, wejścia pióra/paddli, dekodowanie adresów) przeniesiony z personal-004
/// (PetEmulator.Chips.MOS6560) autora; renderer znaków standard/multicolor z personal-002 (Vic6560Display).
/// Delegaty pamięci dostają 14-bitowy adres VIC (mapowanie na szynę CPU VIC-20: <see cref="ToCpuAddress"/>),
/// pamięć koloru - 10-bitowy offset w color RAM.
/// </summary>
public sealed class Vic6560 : IMemoryMapped, IAudioStreamSource
{
    public const int RegisterCount = 16;

    /// <summary>Zegar phi2 PAL (6561) w hercach.</summary>
    public const double PalClockHz = 1_108_404.0;

    /// <summary>Zegar phi2 NTSC (6560) w hercach.</summary>
    public const double NtscClockHz = 1_022_727.0;

    public const int NtscRasterLines = 261;
    public const int NtscCyclesPerLine = 65;
    public const int PalRasterLines = 312;
    public const int PalCyclesPerLine = 71;

    private const int RingCapacity = 1 << 15;
    private const double OutputScale = 12_000; // amplituda pełnej skali (głośność 15) w próbce 16-bit

    /// <summary>16 stałych kolorów VIC-20 (ARGB).</summary>
    public static readonly uint[] Palette =
    [
        0xFF000000, 0xFFFFFFFF, 0xFF782922, 0xFF87D6DD, 0xFFAA5FB6, 0xFF55A049, 0xFF40318D, 0xFFBFCE72,
        0xFFAA7449, 0xFFEAB489, 0xFFB86962, 0xFFC7FFFF, 0xFFEA9FF6, 0xFF94E089, 0xFF8071CC, 0xFFFFFFB2,
    ];

    private readonly Func<ushort, byte> _readMemory;
    private readonly Func<ushort, byte> _readColorRam;
    private readonly byte[] _registers = new byte[RegisterCount];
    private readonly double[] _audioPhases = new double[4];
    private readonly short[] _ring = new short[RingCapacity];
    private readonly object _ringGate = new();
    private int _ringRead, _ringCount;
    private short _lastSample;
    private ushort _noiseLfsr = 0xFFFF;
    private int _rasterLine;
    private long _lineCycles;
    private double _sampleAccumulator;
    private uint[] _frameBuffer = [];

    public Vic6560(Func<ushort, byte> readMemory, Func<ushort, byte> readColorRam, Vic6560Standard standard = Vic6560Standard.Pal, int sampleRate = 44_100)
    {
        ArgumentNullException.ThrowIfNull(readMemory);
        ArgumentNullException.ThrowIfNull(readColorRam);
        if (!Enum.IsDefined(standard)) throw new ArgumentOutOfRangeException(nameof(standard));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        _readMemory = readMemory;
        _readColorRam = readColorRam;
        Standard = standard;
        SampleRate = sampleRate;
    }

    public Vic6560Standard Standard { get; }
    public string Name => Standard == Vic6560Standard.Pal ? "VIC 6561" : "VIC 6560";
    public int SampleRate { get; }
    public double ClockHz => Standard == Vic6560Standard.Pal ? PalClockHz : NtscClockHz;
    public int RasterLines => Standard == Vic6560Standard.Pal ? PalRasterLines : NtscRasterLines;
    public int CyclesPerLine => Standard == Vic6560Standard.Pal ? PalCyclesPerLine : NtscCyclesPerLine;

    /// <summary>Bieżąca linia rastra (0..RasterLines-1).</summary>
    public int RasterLine => _rasterLine;

    // Wejścia zewnętrzne (port sterowania): odczytywane przez $9006-$9009, zapisy CPU są ignorowane.
    public byte LightPenX { get; set; }
    public byte LightPenY { get; set; }
    public byte PaddleX { get; set; }
    public byte PaddleY { get; set; }

    // Konfiguracja ekranu.
    public bool Interlace => (_registers[0x00] & 0x80) != 0;
    public int OriginX => _registers[0x00] & 0x7F;
    public int OriginY => _registers[0x01];
    public int Columns => _registers[0x02] & 0x7F;
    public int Rows => (_registers[0x03] >> 1) & 0x3F;
    public bool DoubleHeightChars => (_registers[0x03] & 0x01) != 0;
    public int CharHeight => DoubleHeightChars ? 16 : 8;

    /// <summary>14-bitowy adres VIC macierzy ekranu: $9005 bity 4-7 -> A10-A13, $9002 bit 7 -> A9.</summary>
    public int ScreenMatrixBase => ((_registers[0x05] & 0xF0) << 6) | ((_registers[0x02] & 0x80) << 2);

    /// <summary>14-bitowy adres VIC generatora znaków: $9005 bity 0-3 -> A10-A13.</summary>
    public int CharMatrixBase => (_registers[0x05] & 0x0F) << 10;

    // Kolory.
    public byte AuxColor => (byte)(_registers[0x0E] >> 4);
    public byte ScreenColor => (byte)(_registers[0x0F] >> 4);
    public byte BorderColor => (byte)(_registers[0x0F] & 0x07);

    /// <summary>Bit 3 $900F = 1 oznacza normalne kolory (KERNAL wpisuje $1B); 0 odwraca znak i tło.</summary>
    public bool ReverseMode => (_registers[0x0F] & 0x08) == 0;

    // Dźwięk.
    public byte Volume => (byte)(_registers[0x0E] & 0x0F);
    public bool Voice1Enabled => (_registers[0x0A] & 0x80) != 0;
    public bool Voice2Enabled => (_registers[0x0B] & 0x80) != 0;
    public bool Voice3Enabled => (_registers[0x0C] & 0x80) != 0;
    public bool NoiseEnabled => (_registers[0x0D] & 0x80) != 0;
    public double Voice1Frequency => Frequency(_registers[0x0A], 256);
    public double Voice2Frequency => Frequency(_registers[0x0B], 128);
    public double Voice3Frequency => Frequency(_registers[0x0C], 64);
    public double NoiseFrequency => Frequency(_registers[0x0D], 32);

    /// <summary>Ostatnio wyrenderowana klatka (ARGB), rozmiar <see cref="FrameWidth"/> x <see cref="FrameHeight"/> = obszar znaków bez ramki.</summary>
    public ReadOnlySpan<uint> FrameBuffer => _frameBuffer;
    public int FrameWidth { get; private set; }
    public int FrameHeight { get; private set; }

    /// <summary>Mapowanie 14-bitowego adresu VIC na szynę CPU VIC-20: A15 = NOT A13 (stąd ekran $1E00 i znaki ROM $8000).</summary>
    public static ushort ToCpuAddress(int vicAddress)
    {
        var low = vicAddress & 0x1FFF;
        if ((vicAddress & 0x2000) == 0) low |= 0x8000;
        return (ushort)low;
    }

    public byte Read(uint offset)
    {
        var register = (int)(offset & 0x0F);
        return register switch
        {
            // $9004 = bity 8-1 rastra, $9003 bit 7 = bit 0 rastra.
            0x03 => (byte)((_registers[0x03] & 0x7F) | ((_rasterLine & 1) << 7)),
            0x04 => (byte)(_rasterLine >> 1),
            0x06 => LightPenX,
            0x07 => LightPenY,
            0x08 => PaddleX,
            0x09 => PaddleY,
            _ => _registers[register],
        };
    }

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x0F);
        if (register is 0x04 or 0x06 or 0x07 or 0x08 or 0x09) return; // raster i wejścia zewnętrzne tylko do odczytu
        _registers[register] = value;
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_audioPhases);
        _noiseLfsr = 0xFFFF;
        _rasterLine = 0;
        _lineCycles = 0;
        _sampleAccumulator = 0;
        LightPenX = LightPenY = PaddleX = PaddleY = 0;
        Array.Clear(_frameBuffer);
        FrameWidth = FrameHeight = 0;
        lock (_ringGate) { _ringRead = _ringCount = 0; }
    }

    public Vic6560State CaptureState()
    {
        lock (_ringGate)
            return new Vic6560State(Vic6560State.CurrentVersion, Standard, SampleRate, (byte[])_registers.Clone(),
                (double[])_audioPhases.Clone(), (short[])_ring.Clone(), _ringRead, _ringCount, _lastSample, _noiseLfsr,
                _rasterLine, _lineCycles, _sampleAccumulator, (uint[])_frameBuffer.Clone(), FrameWidth, FrameHeight,
                LightPenX, LightPenY, PaddleX, PaddleY);
    }

    public void RestoreState(Vic6560State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != Vic6560State.CurrentVersion || state.Standard != Standard || state.SampleRate != SampleRate
            || state.Registers.Length != RegisterCount || state.AudioPhases.Length != 4 || state.Ring.Length != RingCapacity
            || state.RingRead is < 0 or >= RingCapacity || state.RingCount is < 0 or > RingCapacity
            || state.RasterLine is < 0 || state.RasterLine >= RasterLines || state.LineCycles is < 0 || state.LineCycles >= CyclesPerLine
            || !double.IsFinite(state.SampleAccumulator) || state.SampleAccumulator < 0 || state.SampleAccumulator >= ClockHz
            || state.AudioPhases.Any(static phase => !double.IsFinite(phase))
            || state.FrameWidth < 0 || state.FrameHeight < 0 || state.FrameBuffer.Length != state.FrameWidth * state.FrameHeight
            || ((state.FrameWidth == 0) != (state.FrameHeight == 0)))
            throw new ArgumentException("Nieprawidlowy stan VIC-I lub niezgodny standard obrazu.", nameof(state));
        state.Registers.CopyTo(_registers, 0);
        state.AudioPhases.CopyTo(_audioPhases, 0);
        _noiseLfsr = state.NoiseLfsr; _rasterLine = state.RasterLine; _lineCycles = state.LineCycles;
        _sampleAccumulator = state.SampleAccumulator; _frameBuffer = (uint[])state.FrameBuffer.Clone();
        FrameWidth = state.FrameWidth; FrameHeight = state.FrameHeight;
        LightPenX = state.LightPenX; LightPenY = state.LightPenY; PaddleX = state.PaddleX; PaddleY = state.PaddleY;
        lock (_ringGate)
        {
            state.Ring.CopyTo(_ring, 0);
            _ringRead = state.RingRead; _ringCount = state.RingCount; _lastSample = state.LastSample;
        }
    }

    /// <summary>Taktuje układ o <paramref name="cycles"/> cykli phi2: raster (po zawinięciu renderuje klatkę) i próbki audio do pierścienia.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        _lineCycles += cycles;
        while (_lineCycles >= CyclesPerLine)
        {
            _lineCycles -= CyclesPerLine;
            if (++_rasterLine >= RasterLines)
            {
                _rasterLine = 0;
                RenderFrame();
            }
        }

        _sampleAccumulator += (double)cycles * SampleRate;
        while (_sampleAccumulator >= ClockHz)
        {
            _sampleAccumulator -= ClockHz;
            Push(RenderSample());
        }
    }

    /// <summary>Kopiuje gotowe próbki do <paramref name="destination"/>; brakujące uzupełnia ostatnią wartością. Zwraca liczbę prawdziwych próbek.</summary>
    public int ReadSamples(Span<short> destination)
    {
        int copied;
        lock (_ringGate)
        {
            copied = Math.Min(destination.Length, _ringCount);
            for (var index = 0; index < copied; index++)
                destination[index] = _ring[(_ringRead + index) % RingCapacity];
            _ringRead = (_ringRead + copied) % RingCapacity;
            _ringCount -= copied;
            if (copied > 0) _lastSample = destination[copied - 1];
        }
        destination[copied..].Fill(_lastSample);
        return copied;
    }

    /// <summary>Jedna próbka: średnia aktywnych generatorów (±1) razy głośność. Przesuwa fazy o 1/SampleRate.</summary>
    public short RenderSample()
    {
        var dt = 1.0 / SampleRate;
        var sum = 0.0;
        var generators = 0;
        sum += Square(Voice1Enabled, Voice1Frequency, 0, dt, ref generators);
        sum += Square(Voice2Enabled, Voice2Frequency, 1, dt, ref generators);
        sum += Square(Voice3Enabled, Voice3Frequency, 2, dt, ref generators);
        sum += Noise(dt, ref generators);
        if (generators == 0) return 0;
        return (short)Math.Round(sum / generators * Volume / 15.0 * OutputScale);
    }

    /// <summary>
    /// Renderuje obszar znaków (Columns*8 x Rows*CharHeight) do <see cref="FrameBuffer"/>. Bit 3 koloru wybiera tryb komórki:
    /// standard (1 bpp, kolor znaku / tło, zamiana przy <see cref="ReverseMode"/>) albo multicolor (pary bitów: tło, ramka, znak, pomocniczy).
    /// Wołane automatycznie na końcu każdej ramki rastra.
    /// </summary>
    public void RenderFrame()
    {
        // ponytail: render migawkowy całej klatki bez ramki i originu; rysowanie per linia rastra, gdy potrzebne efekty rastrowe.
        var columns = Columns;
        var rows = Rows;
        var charHeight = CharHeight;
        var width = columns * 8;
        var height = rows * charHeight;
        if (width * height != _frameBuffer.Length) _frameBuffer = new uint[width * height];
        FrameWidth = width;
        FrameHeight = height;

        var screenBase = ScreenMatrixBase;
        var charBase = CharMatrixBase;
        var background = Palette[ScreenColor];
        var border = Palette[BorderColor];
        var aux = Palette[AuxColor];
        var reverse = ReverseMode;

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var cellAddress = screenBase + row * columns + column;
                var code = _readMemory((ushort)(cellAddress & 0x3FFF));
                var color = _readColorRam((ushort)(cellAddress & 0x3FF));
                var foreground = Palette[color & 0x07];
                var multicolor = (color & 0x08) != 0;

                for (var line = 0; line < charHeight; line++)
                {
                    var bits = _readMemory((ushort)((charBase + code * charHeight + line) & 0x3FFF));
                    var pixel = (row * charHeight + line) * width + column * 8;
                    if (multicolor)
                    {
                        for (var pair = 0; pair < 4; pair++)
                        {
                            var argb = ((bits >> (6 - pair * 2)) & 0x03) switch
                            {
                                0 => background,
                                1 => border,
                                2 => foreground,
                                _ => aux,
                            };
                            _frameBuffer[pixel + pair * 2] = argb;
                            _frameBuffer[pixel + pair * 2 + 1] = argb;
                        }
                    }
                    else
                    {
                        for (var bit = 0; bit < 8; bit++)
                        {
                            var on = ((bits >> (7 - bit)) & 1) != 0;
                            _frameBuffer[pixel + bit] = on != reverse ? foreground : background;
                        }
                    }
                }
            }
        }
    }

    // Pełny bajt rejestru (z bitem 7 włączenia) wchodzi do dzielnika: $F0 to ~270 Hz, nie ~28 Hz.
    private double Frequency(byte register, int divider) => ClockHz / divider / (256 - register);

    private double Square(bool enabled, double frequency, int index, double dt, ref int generators)
    {
        if (!enabled) return 0;
        _audioPhases[index] = AdvancePhase(_audioPhases[index], frequency, dt);
        generators++;
        return _audioPhases[index] < 0.5 ? 1 : -1;
    }

    private double Noise(double dt, ref int generators)
    {
        if (!NoiseEnabled) return 0;
        var previous = _audioPhases[3];
        _audioPhases[3] = AdvancePhase(previous, NoiseFrequency, dt);
        if (_audioPhases[3] < previous)
        {
            var feedback = (ushort)(((_noiseLfsr >> 14) ^ (_noiseLfsr >> 13)) & 1);
            _noiseLfsr = (ushort)((_noiseLfsr << 1) | feedback);
            if (_noiseLfsr == 0) _noiseLfsr = 0xFFFF;
        }
        generators++;
        return (_noiseLfsr & 1) == 0 ? 1 : -1;
    }

    private static double AdvancePhase(double phase, double frequency, double dt)
    {
        phase += frequency * dt;
        return phase - Math.Floor(phase);
    }

    private void Push(short sample)
    {
        lock (_ringGate)
        {
            if (_ringCount == RingCapacity) { _ringRead = (_ringRead + 1) % RingCapacity; _ringCount--; } // konsument nie nadąża: gubimy najstarszą
            _ring[(_ringRead + _ringCount) % RingCapacity] = sample;
            _ringCount++;
        }
    }
}
