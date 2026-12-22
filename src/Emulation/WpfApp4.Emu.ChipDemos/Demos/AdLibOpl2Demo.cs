using System.Globalization;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje AdLib (YM3812 / OPL2): wykrywanie timerami, strojenie F-Number/Block, ADSR, tryb FM i addytywny, kształty fal, tremolo, wibrato, perkusję i dziewięć kanałów.</summary>
public sealed class AdLibOpl2Demo : ChipDemo
{
    private const long Clock = 4_772_727;
    private const double ChipRate = 49_716d;
    private static readonly int[] ViewRegisters =[0x01, 0xA0, 0xB0, 0xC0, 0x20, 0x23, 0x40, 0x43, 0x60, 0x63, 0x80, 0x83, 0xE0, 0xE3];
    // Operator modulatora kanału c (0–8); nośna to ten sam indeks + 3.
    private static readonly int[] ModulatorOffset = [0, 1, 2, 8, 9, 10, 16, 17, 18];
    private AdLibOpl2 _opl = NewChip();
    private readonly byte[] _shadow = new byte[256];
    private readonly short[] _buffer = new short[1024];

    public override string Id => "opl2.voices";
    public override string Chip => "Yamaha YM3812 (OPL2)";
    public override string Group => "IBM PC";
    public override string Title => "AdLib — FM, obwiednia i wykrywanie";
    public override string Description => "Wykrywa układ timerami jak sterownik AdLib, sprawdza strojenie F-Number/Block, obwiednię ADSR, tryb FM i addytywny oraz kształty fal.";
    public override long ClockHz => Clock;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("fnum", "F-Number", DemoParameterKind.Number, 580, 0, 1023),
        new("block", "Block", DemoParameterKind.Number, 4, 0, 7),
        new("algorithm", "Algorytm", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "FM"), new(1, "Addytywny")]),
        new("feedback", "Sprzężenie zwrotne", DemoParameterKind.Number, 0, 0, 7),
        new("wave", "Kształt fali (E0)", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "Sinus"), new(1, "Półsinus"), new(2, "Wartość bezwzględna"), new(3, "Kwart")]),
        new("attack", "Atak (AR)", DemoParameterKind.Number, 15, 0, 15),
        new("decay", "Zanik (DR)", DemoParameterKind.Number, 4, 0, 15),
        new("sustain", "Podtrzymanie (SL)", DemoParameterKind.Number, 6, 0, 15),
        new("release", "Zwolnienie (RR)", DemoParameterKind.Number, 6, 0, 15),
        new("vibrato", "Wibrato", DemoParameterKind.Toggle, 0, 0, 1),
        new("tremolo", "Tremolo", DemoParameterKind.Toggle, 0, 0, 1),
        new("gate", "Klawisz (key-on)", DemoParameterKind.Toggle, 1, 0, 1),
    ];

    private sealed record Tone(int FNum = 580, int Block = 4, bool Additive = false, int Feedback = 0, int Wave = 0, int Attack = 15, int Decay = 0, int Sustain = 0, int Release = 7,
        int ModulatorLevel = 0x3F, int CarrierLevel = 0, bool Vibrato = false, bool Tremolo = false, bool KeyOn = true);

    protected override void OnReset()
    {
        _opl = NewChip();
        Array.Clear(_shadow);
        Audio = new PcmRing();
        Configure();
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "gate") Record("OPL2", value > 0 ? "klawisz wciśnięty" : "klawisz zwolniony");
        Configure();
    }

    protected override void OnStep(long cycles)
    {
        _opl.Advance(cycles);
        int count;
        do
        {
            count = _opl.ReadSamples(_buffer);
            for (var i = 0; i < count; i++) EmitSample(_buffer[i]);
        } while (count == _buffer.Length);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
        ViewRegisters
            .Select(register => new RegisterView($"${register:X2}", register, _shadow[register])).ToArray();

    protected override string? ReadText()
    {
        var hz = Values["fnum"] * ChipRate / (1 << (20 - (int)Values["block"]));
        return $"Częstotliwość {hz:F1} Hz, status ${_opl.In(0x388):X2}";
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        // Wykrywanie układu jak w sterowniku AdLib: timer 1 (0xFF = 80 µs), timer 2 (0xFF = 320 µs), status 0xC0 / 0xA0, reset flag 0x80.
        var detect = NewChip();
        yield return DemoCheck.Equal("Detekcja: po resecie brak flag", (byte)0, (byte)(detect.In(0x388) & 0xE0));
        Put(detect, 0x02, 0xFF);
        Put(detect, 0x04, 0x01);
        detect.Advance(Clock * 100 / 1_000_000);
        yield return DemoCheck.Equal("Detekcja: timer 1 → status 0xC0", (byte)0xC0, (byte)(detect.In(0x388) & 0xE0));
        Put(detect, 0x04, 0x80);
        yield return DemoCheck.Equal("Detekcja: reset flag (0x80) czyści status", (byte)0, (byte)(detect.In(0x388) & 0xE0));
        Put(detect, 0x03, 0xFF);
        Put(detect, 0x04, 0x02);
        detect.Advance(Clock * 400 / 1_000_000);
        yield return DemoCheck.Equal("Detekcja: timer 2 → status 0xA0", (byte)0xA0, (byte)(detect.In(0x388) & 0xE0));
        Put(detect, 0x04, 0x80);
        Put(detect, 0x04, 0x41);
        detect.Advance(Clock * 100 / 1_000_000);
        yield return DemoCheck.Equal("Maska T1 (bit 6): status ukrywa flagę", (byte)0, (byte)(detect.In(0x388) & 0xE0));
        // IRQ RESET (0x80) kasuje tylko flagi: T2 wystartowany przed zapisem 0x80 nadal ustawia flagę po 320 µs.
        var keep = NewChip();
        Put(keep, 0x03, 0xFF);
        Put(keep, 0x04, 0x02);
        Put(keep, 0x04, 0x80);
        keep.Advance(Clock * 400 / 1_000_000);
        yield return DemoCheck.Equal("Zapis 0x80 nie zatrzymuje T2: status 0xA0 po 400 µs", (byte)0xA0, (byte)(keep.In(0x388) & 0xE0));

        // Częstotliwość tonu: f = fnum · 49716 / 2^(20 − block) (pomiar przejść przez zero).
        foreach (var (fnum, block) in new[] { (580, 4), (1023, 0), (400, 6), (1000, 7) })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tone = Solo(new Tone(FNum: fnum, Block: block), 1.0);
            yield return DemoCheck.WithinPercent($"Wzór f: F-Number {fnum}, blok {block}", fnum * ChipRate / (1 << (20 - block)), AudioAnalysis.ZeroCrossingFrequency(tone, AdLibOpl2.OutputSampleRate), 0.5, "Hz");
        }

        // Obwiednia: poziom podtrzymania SL=8 to 24 dB poniżej SL=0; atak AR=15 jest natychmiastowy; key-off wycisza.
        cancellationToken.ThrowIfCancellationRequested();
        var sustain0 = Tail(Solo(new Tone(Decay: 10, Sustain: 0), 0.6), 0.2);
        var sustain8 = Tail(Solo(new Tone(Decay: 10, Sustain: 8), 0.6), 0.2);
        yield return DemoCheck.Within("ADSR: podtrzymanie SL=8 = −24 dB", -24, AudioAnalysis.Db(AudioAnalysis.Rms(sustain8), AudioAnalysis.Rms(sustain0)), 1, "dB");
        var attack = Solo(new Tone(Attack: 15), 0.1);
        yield return DemoCheck.Within("ADSR: atak AR=15 — pełna amplituda w 2 ms", 0, AudioAnalysis.Db(AudioAnalysis.Peak(attack.AsSpan(0, 200)), AudioAnalysis.Peak(Tail(attack, 0.05))), 0.5, "dB");
        var release = NewChip();
        var held = new Tone(Decay: 10, Sustain: 8, Release: 15);
        ConfigureChannel(release, 0, held);
        Capture(release, 0.1);
        ConfigureChannel(release, 0, held with { KeyOn = false });
        yield return DemoCheck.Within("Key-off wycisza (RR=15)", 0, AudioAnalysis.Rms(Tail(Capture(release, 0.05), 0.03)), 0.005, "RMS");

        // Kształty fal E0 (tylko nośna, tryb addytywny, modulator wyciszony).
        cancellationToken.ThrowIfCancellationRequested();
        var sine = Solo(new Tone(Additive: true, Wave: 0), 0.2);
        yield return DemoCheck.Within("E0=0 sinus: połowa próbek dodatnich", 0.5, AudioAnalysis.DutyCycle(sine), 0.02, "");
        // Wyciszony modulator (TL=63 ≈ −47 dB) nie daje zera, więc progi liczymy od 1% skali.
        const short leak = 330;
        var half = Solo(new Tone(Additive: true, Wave: 1), 0.2);
        yield return DemoCheck.Within("E0=1 półsinus: brak ujemnych próbek", 0, Fraction(half, s => s < -leak), 0.001, "");
        var absolute = Solo(new Tone(Additive: true, Wave: 2), 0.2);
        yield return DemoCheck.Within("E0=2 wartość bezwzględna: brak ujemnych próbek", 0, Fraction(absolute, s => s < -leak), 0.001, "");
        var quarter = Solo(new Tone(Additive: true, Wave: 3), 0.2);
        yield return DemoCheck.Within("E0=3 kwart: połowa próbek zerowa", 0.5, Fraction(quarter, s => Math.Abs(s) < leak), 0.02, "");

        // Tryb FM kontra addytywny: addytywny = suma nośnej i modulatora; FM różni się od tej sumy; sprzężenie zwrotne zmienia przebieg.
        cancellationToken.ThrowIfCancellationRequested();
        var both = Solo(new Tone(Additive: true, ModulatorLevel: 0, CarrierLevel: 0), 0.3);
        var modulatorOnly = Solo(new Tone(Additive: true, ModulatorLevel: 0, CarrierLevel: 0x3F), 0.3);
        var carrierOnly = Solo(new Tone(Additive: true, ModulatorLevel: 0x3F, CarrierLevel: 0), 0.3);
        var fm = Solo(new Tone(Additive: false, ModulatorLevel: 0, CarrierLevel: 0), 0.3);
        var peak = AudioAnalysis.Peak(both) * 32767;
        yield return DemoCheck.Within("Addytywny = suma nośnej i modulatora", 0, MaxSumError(both, modulatorOnly, carrierOnly) / peak, 0.02, "");
        var fmDifference = MaxDifference(fm, both) / peak;
        yield return DemoCheck.True("FM różni się od sumy (modulacja fazy)", fmDifference > 0.05, "różnica > 5% szczytu", $"{fmDifference:P1}");
        var feedback0 = Solo(new Tone(ModulatorLevel: 0, Feedback: 0), 0.3);
        var feedback7 = Solo(new Tone(ModulatorLevel: 0, Feedback: 7), 0.3);
        var feedbackDifference = MaxDifference(feedback0, feedback7) / (AudioAnalysis.Peak(feedback0) * 32767);
        yield return DemoCheck.True("Sprzężenie zwrotne (FB=7) zmienia przebieg", feedbackDifference > 0.05, "różnica > 5% szczytu", $"{feedbackDifference:P1}");

        // Tremolo (DAM=0): głębokość ok. 1 dB; wibrato (DVB=0): odchyłka ok. ±7 centów.
        cancellationToken.ThrowIfCancellationRequested();
        var tremolo = Solo(new Tone(Tremolo: true), 2.0);
        var windows = Enumerable.Range(0, tremolo.Length / 882).Select(i => AudioAnalysis.Peak(tremolo.AsSpan(i * 882, 882))).ToArray();
        yield return DemoCheck.Within("Tremolo DAM=0: głębokość ok. 1 dB", 1, AudioAnalysis.Db(windows.Max(), windows.Min()), 0.5, "dB");
        var vibrato = Solo(new Tone(Vibrato: true), 1.0);
        yield return DemoCheck.Within("Wibrato DVB=0: odchyłka ok. ±7 centów", 7, PeakDeviationCents(vibrato), 1.5, "centów");

        // Dziewięć kanałów melodycznych.
        cancellationToken.ThrowIfCancellationRequested();
        var sounding = Enumerable.Range(0, 9).Count(channel => AudioAnalysis.Rms(Solo(new Tone(), 0.1, channel)) > 0.01);
        yield return DemoCheck.Equal("9 kanałów melodycznych gra", 9, sounding);

        // Tryb rytmiczny (BD bit 5): hi-hat (BD bit 0) na kanale 7 z częstotliwością 440 Hz.
        var drums = NewChip();
        Put(drums, 0xBD, 0x20);
        Put(drums, 0xA7, 0x44);
        Put(drums, 0xB7, 0x12);
        Put(drums, 0x20 + 17, 0x01);
        Put(drums, 0x60 + 17, 0xF0);
        Put(drums, 0x80 + 17, 0x0F);
        yield return DemoCheck.Within("Tryb rytmiczny bez uderzeń jest cichy", 0, AudioAnalysis.Rms(Capture(drums, 0.05)), 0.001, "RMS");
        Put(drums, 0xBD, 0x21);
        var hihat = AudioAnalysis.Rms(Capture(drums, 0.1));
        // Ten wektor daje RMS około 0,006 w ymfm; próg odpowiada pozostałym instrumentom rytmicznym.
        yield return DemoCheck.True("Tryb rytmiczny: hi-hat (BD bit 0) brzmi", hihat > 0.003, "RMS > 0,003", hihat.ToString("F4", CultureInfo.InvariantCulture));

        // Pozostałe cztery instrumenty (YM3812 Application Manual, tryb rytmiczny): BD = kanał 6 (operatory 10h, 13h), SD = operator 14h, TOM = 12h, CYM = 15h.
        // Każdy brzmi dopiero po ustawieniu własnego bitu w BDh (bit 4 BD, 3 SD, 2 TOM, 1 CYM) i milczy bez niego.
        foreach (var (name, bit, operators, channel) in new (string, int, int[], int)[]
                 { ("bass drum", 0x10, [0x10, 0x13], 6), ("snare", 0x08, [0x14], 7), ("tom-tom", 0x04, [0x12], 8), ("talerz", 0x02, [0x15], 8) })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kit = NewChip();
            Put(kit, 0xBD, 0x20);
            Put(kit, 0xA0 + channel, 0x44);
            Put(kit, 0xB0 + channel, 0x12);
            foreach (var op in operators)
            {
                Put(kit, 0x20 + op, 0x01);
                Put(kit, 0x60 + op, 0xF0);
                Put(kit, 0x80 + op, 0x0F);
            }
            var idle = AudioAnalysis.Rms(Capture(kit, 0.05));
            Put(kit, 0xBD, 0x20 | bit);
            var hit = AudioAnalysis.Rms(Capture(kit, 0.1));
            yield return DemoCheck.True($"Tryb rytmiczny: {name} milczy bez bitu i brzmi z nim", idle < 0.001 && hit > 0.003, "RMS < 0,001 bez bitu, > 0,003 z bitem", $"{idle:F4} / {hit:F4}");
        }
    }

    private void Configure()
    {
        var v = Values;
        Put(_opl, 0x01, 0x20, _shadow);  // WS: kształty fal E0 aktywne
        ConfigureChannel(_opl, 0, new Tone(FNum: (int)v["fnum"], Block: (int)v["block"], Additive: v["algorithm"] > 0, Feedback: (int)v["feedback"], Wave: (int)v["wave"],
            Attack: (int)v["attack"], Decay: (int)v["decay"], Sustain: (int)v["sustain"], Release: (int)v["release"], ModulatorLevel: 0x10,
            Vibrato: v["vibrato"] > 0, Tremolo: v["tremolo"] > 0, KeyOn: v["gate"] > 0), _shadow);
    }

    private static AdLibOpl2 NewChip()
    {
        var opl = new AdLibOpl2(Clock);
        Put(opl, 0x01, 0x20);
        return opl;
    }

    private static void Put(AdLibOpl2 opl, int register, int value, byte[]? shadow = null)
    {
        opl.Out(0x388, (byte)register);
        opl.Out(0x389, (byte)value);
        if (shadow is not null) shadow[register] = (byte)value;
    }

    private static void ConfigureChannel(AdLibOpl2 opl, int channel, Tone tone, byte[]? shadow = null)
    {
        var modulator = ModulatorOffset[channel];
        var carrier = modulator + 3;
        var vibrato = tone.Vibrato ? 0x40 : 0;
        var tremolo = tone.Tremolo ? 0x80 : 0;
        Put(opl, 0x20 + modulator, vibrato | 0x21, shadow);          // EGT, mnożnik 1
        Put(opl, 0x20 + carrier, vibrato | tremolo | 0x21, shadow);
        Put(opl, 0x40 + modulator, tone.ModulatorLevel, shadow);
        Put(opl, 0x40 + carrier, tone.CarrierLevel, shadow);
        Put(opl, 0x60 + modulator, 0xF0, shadow);                    // modulator: AR=15, DR=0
        Put(opl, 0x60 + carrier, (tone.Attack << 4) | tone.Decay, shadow);
        Put(opl, 0x80 + modulator, 0x07, shadow);                    // modulator: SL=0, RR=7
        Put(opl, 0x80 + carrier, (tone.Sustain << 4) | tone.Release, shadow);
        Put(opl, 0xE0 + modulator, 0, shadow);
        Put(opl, 0xE0 + carrier, tone.Wave, shadow);
        Put(opl, 0xC0 + channel, (tone.Feedback << 1) | (tone.Additive ? 1 : 0), shadow);
        Put(opl, 0xA0 + channel, tone.FNum & 0xFF, shadow);
        Put(opl, 0xB0 + channel, (tone.KeyOn ? 0x20 : 0) | (tone.Block << 2) | (tone.FNum >> 8), shadow); // key-on na końcu
    }

    private static short[] Solo(Tone tone, double seconds, int channel = 0)
    {
        var opl = NewChip();
        ConfigureChannel(opl, channel, tone);
        return Capture(opl, seconds);
    }

    /// <summary>Wyjście układu w krokach 10 ms (bufor układu ma tylko ok. 0,37 s).</summary>
    private static short[] Capture(AdLibOpl2 opl, double seconds)
    {
        var chunk = Clock / 100;
        var result = new List<short>((int)(seconds * AdLibOpl2.OutputSampleRate));
        var buffer = new short[1024];
        for (var elapsed = 0.0; elapsed < seconds - 1e-9; elapsed += 0.01)
        {
            opl.Advance(chunk);
            var count = opl.ReadSamples(buffer);
            for (var i = 0; i < count; i++) result.Add(buffer[i]);
        }
        return result.ToArray();
    }

    private static short[] Tail(short[] samples, double seconds) => samples[^(int)(seconds * AdLibOpl2.OutputSampleRate)..];
    private static double Fraction(short[] samples, Func<short, bool> predicate) => samples.Count(predicate) / (double)samples.Length;

    private static int MaxDifference(short[] a, short[] b)
    {
        var length = Math.Min(a.Length, b.Length);
        var max = 0;
        for (var i = 0; i < length; i++) max = Math.Max(max, Math.Abs(a[i] - b[i]));
        return max;
    }

    /// <summary>Największy błąd między wyjściem addytywnym a sumą dwóch przebiegów solo (w jednostkach PCM).</summary>
    private static double MaxSumError(short[] both, short[] modulatorOnly, short[] carrierOnly)
    {
        var max = 0;
        for (var i = 0; i < both.Length; i++) max = Math.Max(max, Math.Abs(both[i] - (modulatorOnly[i] + carrierOnly[i])));
        return max;
    }

    /// <summary>Największa odchyłka chwilowej częstotliwości od średniej (centy) z przejść przez zero w górę.</summary>
    private static double PeakDeviationCents(short[] samples)
    {
        var crossings = new List<double>();
        for (var i = 1; i < samples.Length; i++)
            if (samples[i - 1] <= 0 && samples[i] > 0) crossings.Add(i - 1d + (double)-samples[i - 1] / (samples[i] - samples[i - 1]));
        if (crossings.Count < 3) return 0;
        var frequencies = Enumerable.Range(1, crossings.Count - 1).Select(i => AdLibOpl2.OutputSampleRate / (crossings[i] - crossings[i - 1])).ToArray();
        var center = frequencies.Average();
        return frequencies.Max(f => Math.Abs(1200 * Math.Log2(f / center)));
    }
}
