using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions.Chips;
using System.Globalization;
using WpfApp4.Emu.Machines.MegaDrive;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Dźwięk Mega Drive na prawdziwych klasach <see cref="Ym2612"/> (6 kanałów FM po 4 operatory, osiem algorytmów, sprzężenie operatora 1, timery A/B, kanał 6 jako DAC)
/// i <see cref="Sn76489Psg"/> (3 generatory prostokątne i szum). Układy są zapisywane bajtami tak jak z Z80 lub 68000: adres i dane do YM2612, jeden port do PSG.
/// </summary>
public sealed class MegaDriveAudioDemo : ChipDemo
{
    private static readonly MegaDriveProfile Profile = MegaDriveProfile.All[0];
    private static readonly int[] OperatorRegisterOffsets = [0, 8, 4, 12]; // operatory 1..4 leżą w rejestrach +0, +8, +4, +12
    private static readonly byte[] SawTable = Enumerable.Range(0, 64).Select(static i => (byte)(i * 4)).ToArray();
    private static readonly byte[] SquareTable = Enumerable.Range(0, 64).Select(static i => (byte)(i < 32 ? 0xE0 : 0x20)).ToArray();
    private static readonly byte[] SineTable = Enumerable.Range(0, 64).Select(static i => (byte)Math.Round(128 + 120 * Math.Sin(i * Math.Tau / 64))).ToArray();

    private Ym2612 _ym = new();
    private Sn76489Psg _psg = new();
    private readonly int[] _psgPeriods = new int[3];
    private readonly byte[] _psgAttenuation = [15, 15, 15, 15];
    private byte _psgNoise;
    private readonly byte[][] _registers = [new byte[256], new byte[256]];
    private readonly short[] _buffer = new short[1024];
    private long _elapsed;
    private long _ymRemainder;
    private long _nextDacWrite;
    private int _dacIndex;
    private bool _keyDown;

    public override string Id => "megadrive.audio";
    public override string Chip => "YM2612 + SN76489";
    public override string Group => "Mega Drive";
    public override string Title => "Mega Drive — YM2612 (FM, DAC, timery) i SN76489 (PSG)";
    public override string Description => "YM2612 ma sześć kanałów FM po cztery operatory sinusowe łączone jednym z ośmiu algorytmów (z modulacją fazy i sprzężeniem operatora 1), kanał 6 może zostać DAC-iem 8-bitowym, a dwa timery zgłaszają przepełnienie w statusie. SN76489 dodaje trzy generatory prostokątne i generator szumu.";
    public override long ClockHz => Profile.MasterClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("algorithm", "Algorytm FM", DemoParameterKind.Number, 4, 0, 7),
        new("feedback", "Sprzężenie operatora 1", DemoParameterKind.Number, 0, 0, 7),
        new("note", "Dźwięk (półtony od C2)", DemoParameterKind.Number, 24, 0, 60),
        new("modtl", "Poziom modulatorów (TL, 0 = pełny)", DemoParameterKind.Number, 30, 0, 127),
        new("modmul", "Mnożnik modulatorów (MUL)", DemoParameterKind.Number, 2, 0, 15),
        new("attack", "Narastanie (AR)", DemoParameterKind.Number, 31, 0, 31),
        new("hold", "Trzymaj klawisz", DemoParameterKind.Toggle, 0),
        new("dacrate", "DAC: częstotliwość próbek", DemoParameterKind.Number, 8000, 2000, 22050, Unit: "Hz"),
        new("dacwave", "DAC: przebieg", DemoParameterKind.Choice, 0, 0, 2, Choices: [new DemoChoice(0, "piła"), new DemoChoice(1, "prostokąt"), new DemoChoice(2, "sinus")]),
        new("tone1", "PSG: dźwięk 1 (półtony od C3)", DemoParameterKind.Number, 0, 0, 36),
        new("tone2", "PSG: dźwięk 2 (półtony od C3)", DemoParameterKind.Number, 4, 0, 36),
        new("tone3", "PSG: dźwięk 3 (półtony od C3)", DemoParameterKind.Number, 7, 0, 36),
        new("attenuation", "PSG: tłumienie (2 dB na krok, 15 = wyłączony)", DemoParameterKind.Number, 2, 0, 15),
        new("noisemode", "PSG: rodzaj szumu", DemoParameterKind.Choice, 1, 0, 1, Choices: [new DemoChoice(0, "okresowy"), new DemoChoice(1, "biały")]),
        new("noiserate", "PSG: szybkość szumu", DemoParameterKind.Choice, 0, 0, 3, Choices: [new DemoChoice(0, "f/512"), new DemoChoice(1, "f/1024"), new DemoChoice(2, "f/2048"), new DemoChoice(3, "z generatora tonu 3")]),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("fm-algorithms", "FM: algorytmy i sprzężenie", "Cztery operatory sinusowe łączy jeden z ośmiu algorytmów: operatory-modulatory przesuwają fazę następnych, nośniki trafiają na wyjście. Algorytm 0 to łańcuch 1→2→3→4, 7 to cztery nośniki obok siebie; sprzężenie (FB) podaje operatorowi 1 jego własne wyjście.",
            ParameterKeys: ["algorithm", "feedback", "note", "modtl", "modmul", "attack", "hold"]),
        new("fm-dac", "FM: kanał 6 jako DAC", "Rejestr 0x2B bit 7 zamienia kanał 6 w 8-bitowy DAC: bajt zapisany pod 0x2A jest próbką (128 = cisza). Program Z80 gra tak odtwarzane próbki, w demie tablica 64 próbek z wybraną częstotliwością.",
            ParameterKeys: ["dacrate", "dacwave"]),
        new("fm-timers", "FM: timery A i B", "Timer A liczy (1024 − NA) kroków po 144 takty układu, timer B (256 − NB) kroków po 16 × 144 taktów. Przepełnienie ustawia bit 0 (A) lub 1 (B) statusu, o ile włączono flagę (rejestr 0x27 bity 2 i 3); bity 4 i 5 kasują flagi, bit 7 statusu to zajętość po zapisie.",
            ParameterKeys: []),
        new("psg-tones", "PSG: trzy generatory tonu", "Trzy generatory prostokątne z 10-bitowym okresem N grają f = fM / (15 × 32 × N); każdy ma własne 4-bitowe tłumienie co 2 dB (15 = cisza). Bajt z bitem 7 zatrzaskuje rejestr i niskie 4 bity okresu, następny bajt dopisuje wysokie 6 bitów.",
            ParameterKeys: ["tone1", "tone2", "tone3", "attenuation", "hold"]),
        new("psg-noise", "PSG: generator szumu", "16-bitowy rejestr przesuwny: szum biały sprzęga bity 0 i 3, okresowy powtarza się co 16 kroków. Krok co 512, 1024 lub 2048 taktów (fM / 15) albo co pełny okres generatora tonu 3; zapis rejestru szumu ustawia rejestr na 0x8000.",
            ParameterKeys: ["noisemode", "noiserate", "tone3", "attenuation", "hold"]),
    ];

    private bool IsPsg => ScenarioId?.StartsWith("psg", StringComparison.Ordinal) == true;

    protected override void OnReset()
    {
        _ym = new Ym2612();
        _psg = new Sn76489Psg();
        _psg.Reset();
        Array.Fill(_psgAttenuation, (byte)15);
        _psgNoise = 0;
        foreach (var bank in _registers) Array.Clear(bank);
        Audio = new();
        _elapsed = 0;
        _ymRemainder = 0;
        _nextDacWrite = 0;
        _dacIndex = 0;
        _keyDown = false;
        Configure();
    }

    private void Fm(int bank, int address, int value) => WriteFm(_ym, _registers, bank, address, value);

    private static void WriteFm(Ym2612 ym, byte[][]? shadow, int bank, int address, int value)
    {
        ym.WriteAddress(bank, (byte)address);
        ym.WriteData(bank, (byte)value);
        if (shadow is not null) shadow[bank][address] = (byte)value;
    }

    private void Configure()
    {
        var values = Values;
        if (IsPsg)
        {
            ConfigurePsg(values);
            return;
        }
        if (ScenarioId == "fm-dac")
        {
            _ym.Reset();
            Fm(0, 0x2B, 0x80);
            Fm(1, 0xB4 + 2, 0xC0);
            _nextDacWrite = _elapsed;
            Record("YM2612", $"DAC włączony, {values["dacrate"].ToString("0", CultureInfo.InvariantCulture)} próbek/s");
            return;
        }
        ConfigureVoice(_ym, _registers, (int)values["algorithm"], (int)values["feedback"], (int)values["note"], (int)values["modtl"], (int)values["modmul"], (int)values["attack"]);
        if (ScenarioId == "fm-algorithms" && values["hold"] != 0) KeyOn();
        Record("YM2612", $"algorytm {(int)values["algorithm"]}, sprzężenie {(int)values["feedback"]}");
    }

    private void Psg(int value) => _psg.Write((byte)value);

    private void PsgTone(int channel, int period)
    {
        Psg(0x80 | (channel << 5) | (period & 15));
        Psg((period >> 4) & 0x3F);
        _psgPeriods[channel] = period;
    }

    private void PsgVolume(int channel, int attenuation)
    {
        Psg(0x90 | (channel << 5) | attenuation);
        _psgAttenuation[channel] = (byte)attenuation;
    }

    private void ConfigurePsg(IReadOnlyDictionary<string, double> values)
    {
        for (var channel = 0; channel < 3; channel++) PsgTone(channel, PsgPeriod(130.813 * Math.Pow(2, values[$"tone{channel + 1}"] / 12.0)));
        _psgNoise = (byte)(((int)values["noisemode"] << 2) | (int)values["noiserate"]);
        Psg(0xE0 | _psgNoise);
        if (values["hold"] != 0) KeyOn();
        else for (var channel = 0; channel < 4; channel++) PsgVolume(channel, 15);
        Record("SN76489", ScenarioId == "psg-noise" ? $"szum {((_psgNoise & 4) != 0 ? "biały" : "okresowy")}, szybkość {_psgNoise & 3}" : "trzy generatory tonu");
    }

    /// <summary>N = fM / (15 × 32 × f), 10 bitów.</summary>
    private static int PsgPeriod(double hertz) => Math.Clamp((int)Math.Round(Profile.MasterClockHz / 15.0 / (32.0 * hertz)), 1, 1023);

    /// <summary>Kanał 1: operatory 1–3 modulatorami o zadanym TL i MUL, operator 4 nośnikiem (TL 0, MUL 1).</summary>
    private static void ConfigureVoice(Ym2612 ym, byte[][]? shadow, int algorithm, int feedback, int note, int modulatorTl, int modulatorMul, int attack)
    {
        var (fnum, block) = FmPitch(65.406 * Math.Pow(2, note / 12.0));
        WriteFm(ym, shadow, 0, 0xA4, (block << 3) | (fnum >> 8));
        WriteFm(ym, shadow, 0, 0xA0, fnum & 0xFF);
        for (var op = 0; op < 4; op++)
        {
            var offset = OperatorRegisterOffsets[op];
            WriteFm(ym, shadow, 0, 0x30 + offset, op == 3 ? 1 : modulatorMul);
            WriteFm(ym, shadow, 0, 0x40 + offset, op == 3 ? 0 : modulatorTl);
            WriteFm(ym, shadow, 0, 0x50 + offset, attack);
        }
        WriteFm(ym, shadow, 0, 0xB0, (feedback << 3) | algorithm);
        WriteFm(ym, shadow, 0, 0xB4, 0xC0);
    }

    /// <summary>f = fnum × 2^blok × fM / (144 × 2^21); wybiera najmniejszy blok, w którym fnum mieści się w 11 bitach.</summary>
    private static (int Fnum, int Block) FmPitch(double hertz)
    {
        for (var block = 0; block < 8; block++)
        {
            var fnum = (int)Math.Round(hertz * 144.0 * 2097152.0 / (Profile.CpuClockHz * (double)(1 << block)));
            if (fnum <= 2047) return (Math.Max(1, fnum), block);
        }
        return (2047, 7);
    }

    private void KeyOn()
    {
        if (IsPsg)
        {
            var attenuation = (int)Values["attenuation"];
            if (ScenarioId == "psg-tones") for (var channel = 0; channel < 3; channel++) PsgVolume(channel, attenuation);
            else PsgVolume(3, attenuation);
        }
        else Fm(0, 0x28, 0xF0);
        _keyDown = true;
    }

    private void KeyOff()
    {
        if (IsPsg) for (var channel = 0; channel < 4; channel++) PsgVolume(channel, 15);
        else Fm(0, 0x28, 0x00);
        _keyDown = false;
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is "algorithm" or "feedback" or "note" or "modtl" or "modmul" or "attack" or "dacrate" or "dacwave" or "tone1" or "tone2" or "tone3" or "noisemode" or "noiserate") Configure();
        else if (key == "attenuation" && _keyDown && IsPsg) KeyOn();
        else if (key == "hold" && (ScenarioId == "fm-algorithms" || IsPsg))
        {
            if (value != 0) KeyOn();
            else KeyOff();
        }
    }

    protected override void OnStep(long cycles)
    {
        var values = Values;
        var psg = IsPsg;
        var voice = ScenarioId == "fm-algorithms" || psg;
        var dac = ScenarioId == "fm-dac";
        var period = ClockHz * 6 / 10;
        var keyTime = ClockHz * 4 / 10;
        while (cycles > 0)
        {
            var chunk = Math.Min(cycles, ClockHz / 100);
            if (voice && values["hold"] == 0)
            {
                var position = _elapsed % period;
                if (position == 0 && !_keyDown) { KeyOn(); Record("YM2612", "klawisz włączony"); }
                else if (position >= keyTime && _keyDown) { KeyOff(); Record("YM2612", "klawisz zwolniony"); }
                chunk = Math.Min(chunk, position < keyTime ? keyTime - position : period - position);
            }
            if (dac)
            {
                if (_elapsed >= _nextDacWrite)
                {
                    var table = (int)values["dacwave"] switch { 0 => SawTable, 1 => SquareTable, _ => SineTable };
                    Fm(0, 0x2A, table[_dacIndex++ & 63]);
                    _nextDacWrite += (long)(ClockHz / values["dacrate"]);
                }
                chunk = Math.Min(chunk, Math.Max(1, _nextDacWrite - _elapsed));
            }
            int count;
            if (psg)
            {
                _psg.Advance(chunk, Profile.MasterClockHz);
                do
                {
                    count = _psg.ReadSamples(_buffer);
                    for (var i = 0; i < count; i++) EmitSample(_buffer[i]);
                }
                while (count == _buffer.Length);
            }
            else
            {
                _ymRemainder += chunk;
                _ym.Advance(_ymRemainder / MegaDriveProfile.CpuClockDivisor, Profile.CpuClockHz);
                _ymRemainder %= MegaDriveProfile.CpuClockDivisor;
                do
                {
                    count = _ym.ReadSamples(_buffer);
                    for (var i = 0; i < count; i++) EmitSample(_buffer[i]);
                }
                while (count == _buffer.Length);
            }
            _elapsed += chunk;
            cycles -= chunk;
        }
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        if (IsPsg) return ReadPsgRegisters();
        var registers = new List<RegisterView>(24)
        {
            new("STATUS", 0x100, _ym.Status, $"0x{_ym.Status:X2}"),
            new("KEY", 0x28, _registers[0][0x28], _keyDown ? "klawisz wciśnięty" : "klawisz zwolniony"),
            new("A4/A0", 0xA0, _registers[0][0xA0], $"blok {(_registers[0][0xA4] >> 3) & 7}, fnum {((_registers[0][0xA4] & 7) << 8) | _registers[0][0xA0]}"),
            new("B0", 0xB0, _registers[0][0xB0], $"algorytm {_registers[0][0xB0] & 7}, sprzężenie {(_registers[0][0xB0] >> 3) & 7}"),
            new("B4", 0xB4, _registers[0][0xB4], $"L {((_registers[0][0xB4] & 0x80) != 0 ? "tak" : "nie")}, R {((_registers[0][0xB4] & 0x40) != 0 ? "tak" : "nie")}"),
            new("DAC", 0x2A, _registers[0][0x2A], (_registers[0][0x2B] & 0x80) != 0 ? "DAC włączony" : "DAC wyłączony"),
        };
        for (var op = 0; op < 4; op++)
        {
            var offset = OperatorRegisterOffsets[op];
            registers.Add(new($"OP{op + 1} MUL", 0x30 + offset, _registers[0][0x30 + offset], $"×{_registers[0][0x30 + offset] & 15}"));
            registers.Add(new($"OP{op + 1} TL", 0x40 + offset, _registers[0][0x40 + offset], $"{_registers[0][0x40 + offset] & 127}"));
            registers.Add(new($"OP{op + 1} AR", 0x50 + offset, _registers[0][0x50 + offset], $"{_registers[0][0x50 + offset] & 31}"));
        }
        return registers;
    }

    private List<RegisterView> ReadPsgRegisters()
    {
        var registers = new List<RegisterView>(8);
        for (var channel = 0; channel < 3; channel++)
        {
            registers.Add(new($"TON{channel + 1}", channel * 2, (byte)(_psgPeriods[channel] & 0xFF), $"okres {_psgPeriods[channel]} ({Profile.MasterClockHz / 15.0 / (32.0 * Math.Max(1, _psgPeriods[channel])):F1} Hz)"));
            registers.Add(new($"VOL{channel + 1}", channel * 2 + 1, _psgAttenuation[channel], _psgAttenuation[channel] == 15 ? "wyłączony" : $"−{_psgAttenuation[channel] * 2} dB"));
        }
        registers.Add(new("NOISE", 6, _psgNoise, $"{((_psgNoise & 4) != 0 ? "biały" : "okresowy")}, szybkość {_psgNoise & 3}"));
        registers.Add(new("VOL4", 7, _psgAttenuation[3], _psgAttenuation[3] == 15 ? "wyłączony" : $"−{_psgAttenuation[3] * 2} dB"));
        return registers;
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "fm-algorithms" => AlgorithmChecks(),
        "fm-dac" => DacChecks(),
        "fm-timers" => TimerChecks(),
        "psg-tones" => PsgToneChecks(),
        "psg-noise" => PsgNoiseChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private const int SampleRate = Ym2612.OutputSampleRate;

    /// <summary>Kanał 1, C4 (fnum 644, blok 4), operatory 1–4 z MUL 1 i TL 0; klucz tylko na wskazanych operatorach (0–3), reszta ma obwiednię 0.</summary>
    private static short[] Render(int algorithm, int feedback, int[] keyedOperators, int samples = 4410, int tl = 0)
    {
        var ym = new Ym2612();
        WriteFm(ym, null, 0, 0xA4, 0x22);
        WriteFm(ym, null, 0, 0xA0, 0x84);
        foreach (var offset in OperatorRegisterOffsets)
        {
            WriteFm(ym, null, 0, 0x30 + offset, 1);
            WriteFm(ym, null, 0, 0x40 + offset, tl);
            WriteFm(ym, null, 0, 0x50 + offset, 0x1F);
        }
        WriteFm(ym, null, 0, 0xB0, (feedback << 3) | algorithm);
        WriteFm(ym, null, 0, 0xB4, 0xC0);
        var key = 0;
        foreach (var op in keyedOperators) key |= 0x10 << op;
        WriteFm(ym, null, 0, 0x28, key);
        ym.Advance((long)samples * Profile.CpuClockHz / SampleRate + 1, Profile.CpuClockHz);
        var buffer = new short[samples];
        return buffer[..ym.ReadSamples(buffer)];
    }

    private static bool Audible(short[] samples) => samples.Any(static s => Math.Abs(s) > 50);

    private static string Carriers(int algorithm)
    {
        var text = "";
        for (var op = 0; op < 4; op++)
            if (Audible(Render(algorithm, 0, [op], 1000))) text += (op + 1).ToString(CultureInfo.InvariantCulture);
        return text;
    }

    private static readonly string[] ExpectedCarriers = ["4", "4", "4", "4", "24", "234", "234", "1234"];

    private static double Tone(ReadOnlySpan<short> samples, double hertz)
    {
        var coefficient = 2 * Math.Cos(Math.Tau * hertz / SampleRate);
        double q1 = 0, q2 = 0;
        foreach (var sample in samples)
        {
            var q0 = coefficient * q1 - q2 + sample;
            q2 = q1;
            q1 = q0;
        }
        return Math.Sqrt(q1 * q1 + q2 * q2 - q1 * q2 * coefficient) / (samples.Length / 2.0);
    }

    private static IEnumerable<DemoCheck> AlgorithmChecks()
    {
        for (var algorithm = 0; algorithm < 8; algorithm++)
        {
            var carriers = Carriers(algorithm);
            yield return DemoCheck.Equal($"Algorytm {algorithm}: na wyjściu słychać operatory {string.Join(", ", ExpectedCarriers[algorithm].ToCharArray())} (pozostałe tylko modulują)", ExpectedCarriers[algorithm], carriers);
        }

        // Modulacja: operator 3 → 4 w algorytmie 0 zmienia przebieg nośnika, a w algorytmie 7 operatory nie wpływają na siebie
        var chain = Render(0, 0, [2, 3], 1000);
        var carrierOnly = Render(0, 0, [3], 1000);
        var parallel = Render(7, 0, [2, 3], 1000);
        var parallelCarrier = Render(7, 0, [3], 1000);
        var parallelModulator = Render(7, 0, [2], 1000);
        var isSum = true;
        for (var i = 0; i < parallel.Length; i++) isSum &= Math.Abs(parallel[i] - parallelCarrier[i] - parallelModulator[i]) <= 2;
        yield return DemoCheck.True("Algorytm 0: operator 3 moduluje 4 (przebieg inny niż samego nośnika); algorytm 7: operatory się sumują, bez modulacji",
            !chain.SequenceEqual(carrierOnly) && isSum, "łańcuch ≠ nośnik; równoległe = suma", $"łańcuch = nośnik: {chain.SequenceEqual(carrierOnly)}, suma: {isSum}");

        const double c4 = 261.7;
        var plain = Render(7, 0, [0], 8820);
        var fed = Render(7, 7, [0], 8820);
        var plainHarmonic = Tone(plain, 2 * c4) / Math.Max(1, Tone(plain, c4));
        var fedHarmonic = Tone(fed, 2 * c4) / Math.Max(1, Tone(fed, c4));
        yield return DemoCheck.True("Sprzężenie operatora 1: bez niego czysty sinus (2. harmoniczna < 2% podstawowej), z FB = 7 wyraźne harmoniczne (> 10%)", plainHarmonic < 0.02 && fedHarmonic > 0.10, "< 2% i > 10%", $"{plainHarmonic:P1} i {fedHarmonic:P1}");

        var tone = Render(7, 0, [0], 8000);
        var crossings = new List<int>();
        for (var i = 1; i < tone.Length; i++) if (tone[i - 1] < 0 && tone[i] >= 0) crossings.Add(i);
        var hertz = (crossings.Count - 1) * (double)SampleRate / (crossings[^1] - crossings[0]);
        yield return DemoCheck.True("Wysokość: fnum 644 i blok 4 dają f = 644 × 16 × fM / (144 × 2^21) ≈ 261,7 Hz", hertz is > 259.0 and < 264.5, "259,0–264,5 Hz", $"{hertz:F1} Hz");

        var loud = Render(7, 0, [0], 400, 0).Max(static s => Math.Abs((int)s));
        var quiet = Render(7, 0, [0], 400, 16).Max(static s => Math.Abs((int)s));
        yield return DemoCheck.True("Poziom TL: krok 0,75 dB, więc TL 16 to −12 dB (amplituda × 0,251)", Math.Abs((double)quiet / loud - 0.251) < 0.012, "0,251 ± 0,012", $"{(double)quiet / loud:F3}");

        var ym = new Ym2612();
        WriteFm(ym, null, 0, 0xA4, 0x22); WriteFm(ym, null, 0, 0xA0, 0x84);
        WriteFm(ym, null, 0, 0x30, 1); WriteFm(ym, null, 0, 0x40, 0); WriteFm(ym, null, 0, 0x50, 0x1F);
        WriteFm(ym, null, 0, 0x80, 0x0F); // RR = 15: szybkie wybrzmiewanie w oknie 100 ms.
        WriteFm(ym, null, 0, 0xB0, 7); WriteFm(ym, null, 0, 0xB4, 0xC0); WriteFm(ym, null, 0, 0x28, 0x10);
        var buffer = new short[4410];
        ym.Advance(Profile.CpuClockHz / 10, Profile.CpuClockHz);
        ym.ReadSamples(buffer);
        var onLevel = buffer.Max(static s => Math.Abs((int)s));
        WriteFm(ym, null, 0, 0x28, 0x00);
        ym.Advance(Profile.CpuClockHz / 10, Profile.CpuClockHz);
        var count = ym.ReadSamples(buffer);
        var tail = buffer[(count - 200)..count].Max(static s => Math.Abs((int)s));
        yield return DemoCheck.True("Zwolnienie klawisza (0x28) wycisza kanał po fazie wybrzmiewania", onLevel > 1000 && tail < 20, "> 1000 przed, < 20 po", $"{onLevel} przed, {tail} po");

        var muted = new Ym2612();
        WriteFm(muted, null, 0, 0xA4, 0x22); WriteFm(muted, null, 0, 0xA0, 0x84);
        WriteFm(muted, null, 0, 0x30, 1); WriteFm(muted, null, 0, 0x40, 0); WriteFm(muted, null, 0, 0x50, 0x1F);
        WriteFm(muted, null, 0, 0xB0, 7); WriteFm(muted, null, 0, 0xB4, 0x00); WriteFm(muted, null, 0, 0x28, 0x10);
        muted.Advance(Profile.CpuClockHz / 20, Profile.CpuClockHz);
        var silent = new short[2000];
        var read = muted.ReadSamples(silent);
        yield return DemoCheck.True("Rejestr 0xB4: bez bitów L i R (7 i 6) kanał nie trafia na wyjście", read > 0 && silent[..read].All(static s => s == 0), "same zera", $"{read} próbek, maks. {silent[..read].Max(static s => Math.Abs((int)s))}");
    }

    private static IEnumerable<DemoCheck> DacChecks()
    {
        var ym = new Ym2612();
        var buffer = new short[2000];
        WriteFm(ym, null, 0, 0x2A, 0xD0);
        ym.Advance(Profile.CpuClockHz / 100, Profile.CpuClockHz);
        var count = ym.ReadSamples(buffer);
        yield return DemoCheck.True("Bez bitu 7 rejestru 0x2B zapis pod 0x2A niczego nie gra", count > 0 && buffer[..count].All(static s => s == 0), "cisza", $"maks. {buffer[..count].Max(static s => Math.Abs((int)s))}");

        WriteFm(ym, null, 0, 0x2B, 0x80);
        ym.Advance(Profile.CpuClockHz / 100, Profile.CpuClockHz);
        count = ym.ReadSamples(buffer);
        yield return DemoCheck.Equal("DAC: próbka 0xD0 daje (0xD0 − 128) / 128 pełnej skali (5120)", (short)5120, buffer[count - 1]);

        WriteFm(ym, null, 0, 0x2A, 0x80);
        ym.Advance(Profile.CpuClockHz / 100, Profile.CpuClockHz);
        count = ym.ReadSamples(buffer);
        yield return DemoCheck.Equal("DAC: próbka 0x80 to cisza (środek skali)", (short)0, buffer[count - 1]);

        // Kanał 6 FM przy włączonym DAC jest wyciszony: ten sam głos na kanale 6 (bank 1, kanał 3) nie zmienia sumy
        var fm = new Ym2612();
        WriteFm(fm, null, 0, 0x2B, 0x80);
        WriteFm(fm, null, 0, 0x2A, 0x80); // środek skali = cisza DAC
        WriteFm(fm, null, 1, 0xA4 + 2, 0x22); WriteFm(fm, null, 1, 0xA0 + 2, 0x84);
        WriteFm(fm, null, 1, 0x30 + 2, 1); WriteFm(fm, null, 1, 0x40 + 2, 0); WriteFm(fm, null, 1, 0x50 + 2, 0x1F);
        WriteFm(fm, null, 1, 0xB0 + 2, 7); WriteFm(fm, null, 1, 0xB4 + 2, 0xC0);
        WriteFm(fm, null, 0, 0x28, 0x16);
        fm.Advance(Profile.CpuClockHz / 100, Profile.CpuClockHz);
        count = fm.ReadSamples(buffer);
        yield return DemoCheck.True("Przy włączonym DAC kanał 6 FM jest wyciszony (gra tylko DAC)", count > 0 && buffer[..count].All(static s => s == 0), "cisza (DAC = 0)", $"maks. {buffer[..count].Max(static s => Math.Abs((int)s))}");

        WriteFm(fm, null, 0, 0x2B, 0x00);
        fm.Advance(Profile.CpuClockHz / 100, Profile.CpuClockHz);
        count = fm.ReadSamples(buffer);
        yield return DemoCheck.True("Po wyłączeniu DAC kanał 6 gra jako zwykły kanał FM", Audible(buffer[..count]), "słychać", $"maks. {buffer[..count].Max(static s => Math.Abs((int)s))}");
    }

    private static IEnumerable<DemoCheck> TimerChecks()
    {
        var ym = new Ym2612();
        WriteFm(ym, null, 0, 0x24, 1000 >> 2); WriteFm(ym, null, 0, 0x25, 1000 & 3); // NA = 1000: 24 kroki po 144 = 3456
        WriteFm(ym, null, 0, 0x26, 250);                                              // NB = 250: 6 kroków po 2304 = 13 824
        WriteFm(ym, null, 0, 0x27, 0x0F);
        yield return DemoCheck.True("Zapis do układu ustawia bit 7 statusu (zajęty) na 32 takty", (ym.ReadStatus() & 0x80) != 0, "bit 7 = 1", $"0x{ym.ReadStatus():X2}");
        ym.Advance(32, Profile.CpuClockHz);
        yield return DemoCheck.Equal("Po 32 taktach bit zajętości znika", 0, ym.ReadStatus() & 0x80);

        ym.Advance(3456 - 32 - 1, Profile.CpuClockHz);
        var before = ym.ReadStatus() & 3;
        ym.Advance(1, Profile.CpuClockHz);
        yield return DemoCheck.True("Timer A (NA = 1000): przepełnienie po (1024 − 1000) × 144 = 3456 taktach ustawia bit 0 statusu", before == 0 && (ym.ReadStatus() & 3) == 1, "0 → 1", $"{before} → {ym.ReadStatus() & 3}");

        ym.Advance(13_824 - 3456 - 1, Profile.CpuClockHz);
        var beforeB = ym.ReadStatus() & 2;
        ym.Advance(1, Profile.CpuClockHz);
        yield return DemoCheck.True("Timer B (NB = 250): po (256 − 250) × 2304 = 13 824 taktach ustawia bit 1 statusu", beforeB == 0 && (ym.ReadStatus() & 2) == 2, "0 → 2", $"{beforeB} → {ym.ReadStatus() & 2}");

        WriteFm(ym, null, 0, 0x27, 0x1F);
        var afterResetA = ym.ReadStatus() & 3;
        WriteFm(ym, null, 0, 0x27, 0x2F);
        yield return DemoCheck.True("Bit 4 rejestru 0x27 kasuje flagę A, bit 5 flagę B", afterResetA == 2 && (ym.ReadStatus() & 3) == 0, "2, potem 0", $"{afterResetA}, potem {ym.ReadStatus() & 3}");

        var masked = new Ym2612();
        WriteFm(masked, null, 0, 0x24, 0xFF); WriteFm(masked, null, 0, 0x25, 3); // NA = 1023: 1 krok
        WriteFm(masked, null, 0, 0x27, 0x01);                                    // timer biegnie, ale flaga A wyłączona
        masked.Advance(1000, Profile.CpuClockHz);
        yield return DemoCheck.Equal("Bez bitu 2 rejestru 0x27 (włączenie flagi A) timer przepełnia się bez ustawienia flagi", 0, masked.ReadStatus() & 3);
    }
    private static Sn76489Psg NewPsg()
    {
        var psg = new Sn76489Psg();
        psg.Reset();
        return psg;
    }

    private static void PsgTone(Sn76489Psg psg, int channel, int period)
    {
        psg.Write((byte)(0x80 | (channel << 5) | (period & 15)));
        psg.Write((byte)((period >> 4) & 0x3F));
    }

    private static void PsgVolume(Sn76489Psg psg, int channel, int attenuation) => psg.Write((byte)(0x90 | (channel << 5) | attenuation));

    private static short[] RenderPsg(Sn76489Psg psg, int samples)
    {
        psg.Advance((long)samples * Profile.MasterClockHz / SampleRate + 15, Profile.MasterClockHz);
        var buffer = new short[samples];
        return buffer[..psg.ReadSamples(buffer)];
    }

    private static double CountedHertz(short[] samples)
    {
        var middle = (samples.Max() + samples.Min()) / 2.0;
        var crossings = new List<int>();
        for (var i = 1; i < samples.Length; i++) if (samples[i - 1] <= middle && samples[i] > middle) crossings.Add(i);
        return (crossings.Count - 1) * (double)SampleRate / (crossings[^1] - crossings[0]);
    }

    private static int PeakToPeak(short[] samples) => samples.Max() - samples.Min();

    private static IEnumerable<DemoCheck> PsgToneChecks()
    {
        foreach (var (channel, period) in new[] { (0, 254), (1, 190), (2, 127) })
        {
            var psg = NewPsg();
            PsgTone(psg, channel, period);
            PsgVolume(psg, channel, 0);
            var expected = Profile.MasterClockHz / 15.0 / (32.0 * period);
            var measured = CountedHertz(RenderPsg(psg, 8820));
            yield return DemoCheck.True($"Generator tonu {channel + 1}: N = {period} daje f = fM / (15 × 32 × N) = {expected:F1} Hz", Math.Abs(measured / expected - 1) < 0.01, $"{expected:F1} Hz ± 1%", $"{measured:F1} Hz");
        }

        var latch = NewPsg();
        latch.Write(0x85); // kanał 0, ton, niskie 4 bity = 5
        var afterLatch = latch.Capture().TonePeriods[0];
        latch.Write(0x2A); // wysokie 6 bitów = 0x2A
        var afterData = latch.Capture().TonePeriods[0];
        yield return DemoCheck.True("Okres 10-bitowy: bajt z bitem 7 niesie 4 niskie bity, następny bajt 6 wysokich (0x2A5 = 677)", afterLatch == 5 && afterData == 0x2A5, "5 → 0x2A5", $"{afterLatch} → 0x{afterData:X}");

        var one = NewPsg();
        PsgTone(one, 0, 100);
        PsgVolume(one, 0, 0);
        var loud = PeakToPeak(RenderPsg(one, 4410));
        PsgVolume(one, 0, 1);
        RenderPsg(one, 100);
        var next = PeakToPeak(RenderPsg(one, 4410));
        var ratio = (double)next / loud;
        yield return DemoCheck.True("Tłumienie: krok 2 dB (amplituda × 0,794), stan 15 to cisza", Math.Abs(ratio - 0.794) < 0.02, "0,794 ± 0,02", $"{ratio:F3}");

        PsgVolume(one, 0, 15);
        RenderPsg(one, 100);
        yield return DemoCheck.Equal("Tłumienie 15 wycisza generator (amplituda 0)", 0, PeakToPeak(RenderPsg(one, 2000)));

        var single = NewPsg();
        var all = NewPsg();
        foreach (var psg in new[] { single, all })
        {
            PsgTone(psg, 0, 254); PsgTone(psg, 1, 190); PsgTone(psg, 2, 127);
        }
        PsgVolume(single, 0, 0);
        for (var channel = 0; channel < 3; channel++) PsgVolume(all, channel, 0);
        var singlePeak = PeakToPeak(RenderPsg(single, 8820));
        var allPeak = PeakToPeak(RenderPsg(all, 8820));
        yield return DemoCheck.True("Trzy generatory sumują się w jedno wyjście (zakres szczyt-szczyt większy niż jednego)", allPeak > singlePeak * 2, "> 2 × pojedynczy", $"{allPeak} wobec {singlePeak}");
    }

    private static IEnumerable<DemoCheck> PsgNoiseChecks()
    {
        foreach (var (register, clocks, white, label) in new[] { (0x4, 512, true, "biały, f/512"), (0x5, 1024, true, "biały, f/1024"), (0x6, 2048, true, "biały, f/2048"), (0x0, 512, false, "okresowy, f/512") })
        {
            var psg = NewPsg();
            psg.Write((byte)(0xE0 | register));
            ushort expected = 0x8000;
            var good = true;
            for (var shift = 0; shift < 20 && good; shift++)
            {
                var feedback = white ? (expected & 1) ^ ((expected >> 3) & 1) : expected & 1;
                expected = (ushort)((expected >> 1) | (feedback << 15));
                psg.Advance(clocks * 15L, Profile.MasterClockHz);
                good = psg.Capture().NoiseLfsr == expected;
            }
            yield return DemoCheck.True($"Szum {label}: rejestr przesuwny zmienia się co {clocks} taktów fM / 15, sprzężenie {(white ? "bity 0 i 3" : "bit 0")} (20 kroków zgodnych z modelem)", good, "20 zgodnych kroków", good ? "zgodne" : $"niezgodność przy 0x{psg.Capture().NoiseLfsr:X4}");
        }

        var periodic = NewPsg();
        periodic.Write(0xE0);
        periodic.Advance(512 * 15L * 16, Profile.MasterClockHz);
        var white16 = NewPsg();
        white16.Write(0xE4);
        white16.Advance(512 * 15L * 16, Profile.MasterClockHz);
        yield return DemoCheck.True("Szum okresowy powtarza się co 16 kroków (0x8000), biały nie", periodic.Capture().NoiseLfsr == 0x8000 && white16.Capture().NoiseLfsr != 0x8000, "okresowy 0x8000, biały inny", $"0x{periodic.Capture().NoiseLfsr:X4} i 0x{white16.Capture().NoiseLfsr:X4}");

        var linked = NewPsg();
        PsgTone(linked, 2, 4);
        linked.Write(0xE7); // biały, szybkość z generatora tonu 3
        ushort reference = 0x8000;
        for (var shift = 0; shift < 5; shift++) reference = (ushort)((reference >> 1) | ((((reference & 1) ^ ((reference >> 3) & 1))) << 15));
        linked.Advance(4 * 32 * 15L * 5, Profile.MasterClockHz);
        yield return DemoCheck.Equal("Szybkość 3: krok co pełny okres generatora tonu 3 (32 × N = 128 taktów dla N = 4), 5 kroków", reference, linked.Capture().NoiseLfsr);

        var reset = NewPsg();
        reset.Write(0xE4);
        reset.Advance(512 * 15L * 3, Profile.MasterClockHz);
        var moved = reset.Capture().NoiseLfsr;
        reset.Write(0xE4);
        yield return DemoCheck.True("Zapis rejestru szumu ustawia rejestr przesuwny na 0x8000", moved != 0x8000 && reset.Capture().NoiseLfsr == 0x8000, "zmieniony → 0x8000", $"0x{moved:X4} → 0x{reset.Capture().NoiseLfsr:X4}");

        var noise = NewPsg();
        noise.Write(0xE4);
        noise.Write(0xF0);
        var audible = RenderPsg(noise, 4410);
        noise.Write(0xFF);
        RenderPsg(noise, 100);
        var silent = RenderPsg(noise, 4410);
        yield return DemoCheck.True("Kanał szumu gra przy tłumieniu 0 (zmienia poziom), a przy 15 milknie", PeakToPeak(audible) > 1000 && PeakToPeak(silent) == 0, "szczyt-szczyt > 1000, potem 0", $"{PeakToPeak(audible)}, potem {PeakToPeak(silent)}");
    }
}
