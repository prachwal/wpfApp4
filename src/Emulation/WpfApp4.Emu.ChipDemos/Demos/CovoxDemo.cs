using System.Globalization;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Covox Speech Thing: 8-bitowy DAC na danych LPT1 (378h). Program sam odmierza tempo zapisów; układ uśrednia wartość po oknach
/// próbki 44 100 Hz i filtruje DC. Demo odtwarza zapisy w zadanym tempie i sprawdza fizykę: częstotliwość, amplitudę, uśrednianie,
/// filtr DC, ciszę po resecie i zgodność licznika zapisów.
/// </summary>
public sealed class CovoxDemo : ChipDemo
{
    // 100 taktów na próbkę 44,1 kHz: okna uśredniania są całkowite, więc sprawdzenia są dokładne (nie zależą od zaokrągleń).
    private const long Clock = 4_410_000;
    private const double Gain = Covox.Gain;
    private const double FullScale = 127 * 256;   // (wartość − 128) × 256 dla wartości 255
    private static readonly string[] WaveNames = ["Sinus", "Trójkąt", "Prostokąt", "Szum", "Rampa 0–255"];

    private Covox _dac = new(Clock);
    private readonly short[] _scratch = new short[4096];
    private long _base;      // cykl startu harmonogramu zapisów (po zmianie tempa / wznowieniu gry)
    private long _index;     // indeks kolejnego zapisu od _base
    private long _elapsed;   // cykl, do którego układ jest już przesunięty
    private uint _noise = 0xACE1;

    public override string Id => "covox.dac";
    public override string Chip => "Covox";
    public override string Group => "IBM PC";
    public override string Title => "Covox Speech Thing — DAC na LPT1";
    public override string Description => "Zapisuje bajty na 378h w zadanym tempie; układ uśrednia je po oknach 44,1 kHz i filtruje DC. Sprawdza sinus, amplitudę, uśrednianie, filtr DC, ciszę po resecie i licznik zapisów.";
    public override long ClockHz => Clock;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("wave", "Przebieg", DemoParameterKind.Choice, 0, 0, 4, Choices: [new(0, WaveNames[0]), new(1, WaveNames[1]), new(2, WaveNames[2]), new(3, WaveNames[3]), new(4, WaveNames[4])]),
        new("tone", "Częstotliwość tonu", DemoParameterKind.Number, 440, 50, 2000, Unit: "Hz"),
        new("rate", "Częstotliwość próbkowania", DemoParameterKind.Number, 11025, 7000, 22050, Unit: "Hz"),
        new("amp", "Amplituda (kroki DAC)", DemoParameterKind.Number, 127, 0, 127),
        new("play", "Gra (zapisy na 378h)", DemoParameterKind.Toggle, 1, 0, 1),
    ];

    protected override void OnReset()
    {
        _dac = new Covox(Clock);
        _base = _index = _elapsed = 0;
        _noise = 0xACE1;
        Audio = new PcmRing(Covox.OutputSampleRate);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "wave":
                Record("Covox", $"przebieg: {WaveNames[(int)value]}");
                break;
            case "tone":
                Record("Covox", $"ton {value:0} Hz");
                break;
            case "rate":
                Restart();
                Record("Covox", $"próbkowanie {value:0} Hz");
                break;
            case "play":
                if (value > 0) Restart();
                Record("Covox", value > 0 ? "gra" : "stop (zatrzask trzyma ostatnią wartość)");
                break;
        }
    }

    /// <summary>Nowy harmonogram zapisów od bieżącego cyklu (zmiana tempa, wznowienie): bez cofania czasu w układzie.</summary>
    private void Restart()
    {
        _base = _elapsed;
        _index = 0;
    }

    protected override void OnStep(long cycles)
    {
        var end = Cycle + cycles;
        var rate = (long)Values["rate"];
        if (Values["play"] > 0)
        {
            while (true)
            {
                var due = _base + _index * Clock / rate;
                if (due >= end) break;
                _dac.Advance(due - _elapsed);
                _elapsed = due;
                _dac.Write(Level(Values["wave"], Values["tone"], Values["amp"], rate, _index, ref _noise));
                _index++;
            }
        }
        _dac.Advance(end - _elapsed);
        _elapsed = end;
        Drain(_dac, _scratch, EmitSample);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
        [
            new RegisterView("378h (dane)", 0x00, _dac.LastValue),
            new RegisterView("Zapisy", 0x01, (byte)(_dac.Writes & 0xFF), _dac.Writes.ToString(CultureInfo.InvariantCulture)),
        ];

    protected override string? ReadText() =>
        $"Zapisy {_dac.Writes}, ostatnia 0x{_dac.LastValue:X2} ({_dac.LastValue}), próbkowanie {Values["rate"]:0} Hz, bufor {_dac.AudioStats.Buffered}, pominięte {_dac.AudioStats.Dropped}";

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        // 1. Stały sinus 440 Hz zapisywany co 11 025 Hz: częstotliwość z zero-crossing w strumieniu 44 100 Hz (po 0,1 s rozgrzania).
        var tone = PlayTone(0, 440, 127, 11_025, 1.0);
        var toneSamples = tone.Out.Skip(4_410).ToArray();
        yield return DemoCheck.WithinPercent("Sinus 440 Hz (zero-crossing, 44,1 kHz)", 440, AudioAnalysis.ZeroCrossingFrequency(toneSamples, Covox.OutputSampleRate), 3, "Hz");

        // 2. Amplituda: pełna skala 127 kroków × 256 × Gain 0,5 = 16 256 (schodki 11 025 Hz i filtr DC: odchyłka rzędu 0,3 %).
        var peakFull = Peak(toneSamples);
        yield return DemoCheck.WithinPercent("Amplituda sinusa 127 kroków = 127 × 256 × 0,5", FullScale * Gain, peakFull, 3, "");

        cancellationToken.ThrowIfCancellationRequested();

        // 3. Liniowość: poziom 63 kroki daje połowę amplitudy pełnej skali (63 × 256 × 0,5 = 8 064).
        var half = PlayTone(0, 440, 63, 11_025, 1.0).Out.Skip(4_410).ToArray();
        yield return DemoCheck.WithinPercent("Amplituda proporcjonalna do poziomu (63 kroki)", 63 * 256 * Gain, Peak(half), 3, "");

        // 4. Uśrednianie: pół okna próbki (100 taktów) na +127, pół na 0 V → pierwsza próbka = Gain × (127/2) × 256 × α (α = filtr DC).
        var first = new Rig();
        first.Dac.Write(0xFF);
        first.Advance(50);
        first.Dac.Write(0x80);
        first.Advance(50);
        var alpha = Math.Exp(-2 * Math.PI * Covox.DcCutoffHz / Covox.OutputSampleRate);
        yield return DemoCheck.WithinPercent("Uśrednianie: pół okna na +127 (y0 = Gain·63,5·256·α)", Gain * 63.5 * 256 * alpha, first.Out[0], 1, "");

        // Kolejność zapisów w oknie nie ma znaczenia: pół okna na 0 V, potem +127 daje ten sam wynik.
        var reversed = new Rig();
        reversed.Dac.Write(0x80);
        reversed.Advance(50);
        reversed.Dac.Write(0xFF);
        reversed.Advance(50);
        yield return DemoCheck.Equal("Uśrednianie: kolejność w oknie bez znaczenia", first.Out[0], reversed.Out[0]);

        // 5. Filtr DC: po τ = 1/(2π·10 Hz) = 15,9 ms (701 próbek) poziom spada do 1/e; po 0,3 s stała wartość znika.
        var dc = new Rig();
        dc.Dac.Write(0xFF);
        dc.Advance(Clock * 3 / 10);
        yield return DemoCheck.WithinPercent("Filtr DC: po 701 próbkach spadek do 1/e", Math.Exp(-1), dc.Out[701] / (double)dc.Out[0], 3, "");
        yield return DemoCheck.Within("Filtr DC: stała wartość zanika (po 0,3 s)", 0, dc.Out[^1], 2, "krok");

        cancellationToken.ThrowIfCancellationRequested();

        // 6. Reset: układ wraca do 0 V (cisza, bez resztek filtra).
        var reset = PlayTone(0, 440, 127, 11_025, 0.05);
        reset.Dac.Reset();
        reset.Out.Clear();
        reset.Advance(Clock / 10);
        yield return DemoCheck.Equal("Reset: po 0,1 s same zera", 0, reset.Out.Count(static sample => sample != 0));

        // 7. Licznik zapisów zgodny z liczbą wykonanych OUT; próbki 44,1 kHz = takty / 100 (1 000 zapisów co 400 taktów + 0,1 s).
        var counted = new Rig();
        for (var n = 0; n < 1_000; n++)
        {
            counted.Advance(400);                       // 4 410 000 / 11 025 Hz = 400 taktów na zapis
            counted.Dac.Write((byte)(n & 0xFF));
        }
        counted.Advance(Clock / 10);
        yield return DemoCheck.Equal("Zapisy 378h: licznik = liczba OUT", 1_000L, counted.Dac.Writes);
        yield return DemoCheck.Equal("Próbki 44,1 kHz: (1 000 × 400 + 0,1 s) / 100 = 8 410", 8_410, counted.Out.Count);
    }

    /// <summary>Zapisy przebiegu o częstotliwości <paramref name="tone"/> co <paramref name="rate"/> Hz przez <paramref name="seconds"/> s.</summary>
    private static Rig PlayTone(int wave, double tone, double amp, long rate, double seconds)
    {
        var rig = new Rig();
        var noise = 0xACE1u;
        var writes = (long)(seconds * rate);
        long previous = 0;
        for (long n = 0; n < writes; n++)
        {
            var due = n * Clock / rate;
            rig.Advance(due - previous);
            previous = due;
            rig.Dac.Write(Level(wave, tone, amp, rate, n, ref noise));
        }
        rig.Advance((long)(seconds * Clock) - previous);
        return rig;
    }

    /// <summary>Wartość DAC (0..255) dla zapisu o indeksie <paramref name="index"/>: faza z liczby zapisów, kształt przebiegu, amplituda w krokach.</summary>
    private static byte Level(double wave, double tone, double amp, long rate, long index, ref uint noise)
    {
        var phase = index * tone / rate;
        phase -= Math.Floor(phase);
        double shape;
        switch ((int)wave)
        {
            case 0: shape = Math.Sin(Math.Tau * phase); break;
            case 1: shape = phase < 0.5 ? 4 * phase - 1 : 3 - 4 * phase; break;
            case 2: shape = phase < 0.5 ? 1 : -1; break;
            case 3:
                noise = (noise >> 1) ^ ((0u - (noise & 1u)) & 0xB400u);
                shape = ((noise & 0xFF) - 127.5) / 127.5;
                break;
            default: shape = 2 * phase - 1; break;   // rampa: 0..255
        }
        return (byte)Math.Clamp(Math.Round(128 + amp * shape), 0, 255);
    }

    private static double Peak(short[] samples) => (samples.Max(static s => (int)s) - samples.Min(static s => (int)s)) / 2.0;

    private static void Drain(Covox dac, short[] scratch, Action<short> sink)
    {
        int count;
        do
        {
            count = dac.ReadSamples(scratch);
            for (var i = 0; i < count; i++) sink(scratch[i]);
        } while (count == scratch.Length);
    }

    /// <summary>Zestaw do sprawdzeń: sam Covox, zegar z taktami i kolektor próbek 44,1 kHz.</summary>
    private sealed class Rig
    {
        private readonly short[] _scratch = new short[4096];

        public Rig() => Dac = new Covox(Clock);

        public Covox Dac { get; private set; }
        public List<short> Out { get; } = [];

        public void Advance(long cycles)
        {
            Dac.Advance(cycles);
            Drain(Dac, _scratch, Out.Add);
        }
    }
}
