using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje Sound Blaster 2.0: reset DSP, wersję, DAC, tempo (stała czasowa), DMA single-cycle i auto-init, przerwania, pauzę i głośnik.</summary>
public sealed class SoundBlasterDemo : ChipDemo
{
    private const long Clock = 4_772_727;
    private const int BufferAddress = 0x2000;
    private Rig _rig = new();

    public override string Id => "sb.dsp-dma";
    public override string Chip => "Sound Blaster 2.0 (DSP 2.01)";
    public override string Group => "IBM PC";
    public override string Title => "Sound Blaster — DSP, DMA i przerwania";
    public override string Description => "Resetuje DSP, czyta wersję, odtwarza próbki z DMA 8237 (single-cycle i auto-init) i sprawdza tempo, IRQ, pauzę i głośnik.";
    public override long ClockHz => Clock;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("tc", "Stała czasowa (TC)", DemoParameterKind.Number, 210, 0, 255),
        new("mode", "Tryb DMA", DemoParameterKind.Choice, 1, 0, 1, Choices: [new(0, "Single-cycle (14h)"), new(1, "Auto-init (1Ch)")]),
        new("tone", "Ton (Hz)", DemoParameterKind.Number, 1000, 100, 5000, Unit: "Hz"),
        new("pause", "Pauza (D0/D4)", DemoParameterKind.Toggle, 0, 0, 1),
        new("speaker", "Głośnik (D1/D3)", DemoParameterKind.Toggle, 1, 0, 1),
        new("play", "Odtwórz", DemoParameterKind.Action, 0, 0, 1),
    ];

    protected override void OnReset()
    {
        _rig = new Rig { Sink = EmitSample };
        _rig.Reset();
        Audio = new PcmRing();
        _rig.Dsp(0x40, (byte)Values["tc"]);
        _rig.Dsp(Values["speaker"] > 0 ? (byte)0xD1 : (byte)0xD3);
        // Start interaktywny od razu gra (wcześniej DMA ruszało dopiero po „Odtwórz”, więc demo milczało).
        StartPlayback();
        if (Values["pause"] > 0) _rig.Dsp(0xD0);
    }

    private void StartPlayback()
    {
        Play(_rig, (int)Values["mode"], (int)Values["tone"], out var length);
        Record("DMA", $"start, {length} próbek w bloku");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "tc":
                _rig.Dsp(0x40, (byte)value);
                break;
            case "pause":
                _rig.Dsp(value > 0 ? (byte)0xD0 : (byte)0xD4);
                Record("DSP", value > 0 ? "pauza" : "wznowienie");
                break;
            case "speaker":
                _rig.Dsp(value > 0 ? (byte)0xD1 : (byte)0xD3);
                Record("DSP", value > 0 ? "głośnik włączony" : "głośnik wyłączony");
                break;
            case "mode" or "tone":
            case "play" when value > 0:
                StartPlayback();
                break;
        }
    }

    /// <summary>Ładuje jeden okres sinusa do pamięci i uruchamia odtwarzanie w wybranym trybie.</summary>
    private static void Play(Rig rig, int mode, int tone, out int length)
    {
        length = Math.Clamp((int)Math.Round(rig.Sb.Rate / (double)tone), 2, 4096);
        Array.Copy(Sine(length), 0, rig.Memory, BufferAddress, length);
        if (mode == 1)
        {
            rig.Dma(0x59, BufferAddress, length);
            rig.Dsp(0x48, (byte)(length - 1), (byte)((length - 1) >> 8), 0x1C);
        }
        else
        {
            rig.Dma(0x49, BufferAddress, length);
            rig.Dsp(0x14, (byte)(length - 1), (byte)((length - 1) >> 8));
        }
    }

    protected override void OnStep(long cycles) => _rig.Pump(cycles);

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
        [new RegisterView("0x22C", 0x0C, _rig.Read(0x22C)), new RegisterView("TC", 0x40, (byte)Values["tc"])];

    protected override string? ReadText() =>
        $"DSP: {_rig.Sb.State}, tempo {_rig.Sb.Rate} Hz, bloki {_rig.Sb.Blocks}, IRQ {(_rig.Sb.IrqPending ? "czeka" : "brak")}, odrzucone zapisy {_rig.Sb.DroppedWrites}";

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        // Reset DSP: 1, potem 0 na porcie 226h; odpowiedź 0xAA z 22Ah po ustawieniu bitu 7 w 22Eh.
        var rig = new Rig();
        rig.Reset();
        yield return DemoCheck.Equal("Reset: dane gotowe (22Eh bit 7)", (byte)0x80, (byte)(rig.Read(0x22E) & 0x80));
        yield return DemoCheck.Equal("Reset: odpowiedź 0xAA z 22Ah", (byte)0xAA, rig.Read(0x22A));

        // Wersja DSP (E1h): 2.01.
        rig.Dsp(0xE1);
        var major = rig.Read(0x22A);
        var minor = rig.Read(0x22A);
        yield return DemoCheck.Equal("Wersja DSP (E1h)", "2.01", $"{major}.{minor:00}");

        // Direct DAC (10h): wartość bez znaku 0xC0 to +50% skali = 16384 w każdej próbce.
        var samples = new List<short>();
        rig.Sink = samples.Add;
        rig.Dsp(0x10, 0xC0);
        samples.Clear();
        rig.Run(0.001);
        yield return DemoCheck.True("DAC 0xC0 = +50% skali (16384)", samples.Count > 0 && samples.TakeLast(8).All(static s => Math.Abs(s - 16384) <= 64), "16384 (±64) w końcowych próbkach po ustaleniu filtra wyjścia", samples.Count == 0 ? "brak próbek" : $"min {samples.Min()}, max {samples.Max()}");

        // Tempo: próbkowanie = 1 000 000 / (256 − TC); TC 156 → 10 000 Hz.
        rig.Dsp(0x40, 156);
        yield return DemoCheck.Equal("Tempo: TC=156 → 10 000 Hz", 10_000, rig.Sb.Rate);

        // Skrajne stałe czasowe: TC=0 → 1 000 000 / 256 ≈ 3906 Hz.
        rig.Dsp(0x40, 0);
        yield return DemoCheck.Equal("Tempo: TC=0 → 3906 Hz (najwolniejsze)", 3906, rig.Sb.Rate);
        rig.Dsp(0x40, 156);

        // SB 2.0 nie ma miksera (rejestry indeks/dane 224h/225h pojawiają się dopiero w SB Pro z DSP 3.xx): porty nie odpowiadają, a DSP nie reaguje na zapis 04h/22h.
        rig.Sb.Out(0x224, 0x22);
        rig.Sb.Out(0x225, 0xFF);
        yield return DemoCheck.True("Brak miksera SB 2.0: 224h/225h zwracają FFh, DSP bez zmian", rig.Read(0x224) == 0xFF && rig.Read(0x225) == 0xFF && rig.Sb.Rate == 10_000, "FFh, FFh, tempo 10 000 Hz", $"{rig.Read(0x224):X2}h, {rig.Read(0x225):X2}h, {rig.Sb.Rate} Hz");

        // Single-cycle 8-bit (14h): 100 bajtów rampy 0..99 po 100 µs/próbka = 10 ms; IRQ dopiero po końcu bloku.
        cancellationToken.ThrowIfCancellationRequested();
        var ramp = Enumerable.Range(0, 100).Select(static i => (byte)i).ToArray();
        Array.Copy(ramp, 0, rig.Memory, BufferAddress, ramp.Length);
        rig.Dma(0x49, BufferAddress, ramp.Length);
        samples.Clear();
        rig.Dsp(0x14, 99, 0);
        samples.Clear();
        rig.Run(0.009);
        yield return DemoCheck.Equal("IRQ nie przed końcem bloku (9 ms)", 0, rig.Irqs);
        rig.Run(0.002);
        yield return DemoCheck.Equal("IRQ po końcu bloku (11 ms)", 1, rig.Irqs);
        yield return DemoCheck.Equal("Single-cycle kończy DMA po bloku", false, rig.Sb.DmaActive);
        var expected = ramp.Select(static b => (short)((b - 128) << 8)).ToArray();
        var played = Runs(samples);
        // Wyjście SB jest interpolowane i filtrowane (bez schodków): od najniższego punktu (po opadnięciu z poprzedniego poziomu DAC) rampa DMA ma rosnąć monotonicznie do poziomu ostatniej próbki.
        var low = played.Length == 0 ? 0 : Array.IndexOf(played, played.Min());
        var monotonic = played.Length - low > 100 && Enumerable.Range(low + 1, played.Length - low - 1).All(i => played[i] >= played[i - 1]);
        var inOrder = monotonic && played[low] <= -30000 && played[^1] > expected[^1] - 5000 && played[^1] <= expected[^1];
        yield return DemoCheck.True($"Próbki z DMA w kolejności ({played.Length} próbek wyjścia)", inOrder, "rampa rosnąca od -32768 do " + expected[^1], played.Length == 0 ? "brak próbek" : $"min {played[low]}, koniec {played[^1]}, monotonicznie: {monotonic}");
        _ = rig.Read(0x22E);
        yield return DemoCheck.Equal("Potwierdzenie IRQ odczytem 22Eh", false, rig.Sb.IrqPending);

        // Auto-init (1Ch) z blokiem 22 próbek = jeden okres sinusa; częstotliwość = tempo / 22.
        cancellationToken.ThrowIfCancellationRequested();
        var auto = new Rig();
        auto.Reset();
        auto.Dsp(0x40, 210);
        Array.Copy(Sine(22), 0, auto.Memory, BufferAddress, 22);
        auto.Dma(0x59, BufferAddress, 22);
        auto.Dsp(0x48, 21, 0, 0x1C);
        var wave = new List<short>();
        auto.Sink = wave.Add;
        auto.Run(0.05);
        var expectedHz = 1_000_000d / (256 - 210) / 22;
        yield return DemoCheck.WithinPercent("Auto-init: częstotliwość = tempo / 22", expectedHz, AudioAnalysis.ZeroCrossingFrequency(wave.ToArray(), 44_100), 0.5, "Hz");
        yield return DemoCheck.Within("Auto-init: IRQ co blok (50 ms ≈ 49,4 bloku)", 49.4, auto.Irqs, 1, "IRQ");

        // Pauza (D0h) zatrzymuje pobieranie z DMA; D4h wznawia.
        auto.Dsp(0xD0);
        var readsPaused = auto.Reads;
        auto.Run(0.005);
        yield return DemoCheck.Equal("Pauza (D0h): DMA nie pobiera próbek", 0L, auto.Reads - readsPaused);
        auto.Dsp(0xD4);
        var readsResumed = auto.Reads;
        auto.Run(0.005);
        yield return DemoCheck.True("Wznowienie (D4h): DMA znów pobiera", auto.Reads > readsResumed, "odczyty > 0", $"{auto.Reads - readsResumed}");

        // Wyjście z auto-init (DAh): po bieżącym bloku DMA przestaje.
        auto.Dsp(0xDA);
        auto.Run(0.005);
        yield return DemoCheck.Equal("Wyjście z auto-init (DAh): DMA zatrzymane", false, auto.Sb.DmaActive);

        // Głośnik: D1h/D3h, odczyt stanu D8h = FFh (włączony) / 00h (wyłączony).
        var speaker = new Rig();
        speaker.Reset();
        _ = speaker.Read(0x22A);                       // odpowiedź 0xAA po resecie
        speaker.Dsp(0xD1, 0xD8);
        yield return DemoCheck.Equal("Głośnik włączony: D8h = FFh", (byte)0xFF, speaker.Read(0x22A));
        speaker.Dsp(0xD3, 0xD8);
        yield return DemoCheck.Equal("Głośnik wyłączony: D8h = 00h", (byte)0x00, speaker.Read(0x22A));

        // Wyciszenie: D3h zeruje wyjście audio (DMA dalej pobiera próbki i zgłasza IRQ); D1h przywraca dźwięk.
        var mute = new Rig();
        mute.Reset();
        mute.Dsp(0x40, 210);
        Array.Copy(Sine(22), 0, mute.Memory, BufferAddress, 22);
        mute.Dma(0x59, BufferAddress, 22);
        mute.Dsp(0x48, 21, 0, 0x1C);
        mute.Dsp(0xD1);
        var irqsBeforeMute = mute.Irqs;
        mute.Dsp(0xD3);
        var silent = new List<short>();
        mute.Sink = silent.Add;
        mute.Run(0.02);
        var irqsMuted = mute.Irqs - irqsBeforeMute;
        mute.Dsp(0xD1);
        var audible = new List<short>();
        mute.Sink = audible.Add;
        mute.Run(0.02);
        var silentRms = AudioAnalysis.Rms(silent.ToArray());
        var audibleRms = AudioAnalysis.Rms(audible.ToArray());
        yield return DemoCheck.True("Głośnik: D3h wycisza (RMS ~0), D1h przywraca dźwięk; IRQ dalej", silentRms < 0.001 && audibleRms > 0.1 && irqsMuted > 0,
            "RMS ~0 po D3h, > 0,1 po D1h, IRQ > 0 po D3h", $"RMS {silentRms:F4} / {audibleRms:F4}, IRQ {irqsMuted}");
    }

    /// <summary>Zwija kolejne powtórzenia tej samej próbki (DSP trzyma próbkę między taktami tempa).</summary>
    private static short[] Runs(IEnumerable<short> samples)
    {
        var result = new List<short>();
        foreach (var sample in samples)
            if (result.Count == 0 || result[^1] != sample) result.Add(sample);
        return result.ToArray();
    }

    private static byte[] Sine(int length) =>
        Enumerable.Range(0, length).Select(i => (byte)Math.Clamp(Math.Round(128 + 127 * Math.Sin(Math.Tau * i / length)), 0, 255)).ToArray();

    /// <summary>Zestaw: Sound Blaster, 8237 (kanał 1) i pamięć; ten sam wzorzec co PcBus (DMA jest źródłem bajtów dla DSP).</summary>
    private sealed class Rig
    {
        private readonly Dma8237 _dma = new();
        private readonly byte[] _memory = new byte[0x10000];
        private readonly MemoryDma _source;
        private readonly short[] _scratch = new short[2048];

        public Rig()
        {
            _source = new MemoryDma(_dma, _memory);
            Sb = new SoundBlaster(Clock, _source, () => Irqs++);
        }

        public SoundBlaster Sb { get; }
        public int Irqs { get; private set; }
        public long Reads => _source.Reads;
        public byte[] Memory => _memory;
        public Action<short>? Sink { get; set; }

        public void Reset()
        {
            Sb.Out(0x226, 1);
            Run(3e-6);
            Sb.Out(0x226, 0);
        }

        public byte Read(ushort port) => Sb.In(port);

        /// <summary>Zapis do DSP z czekaniem na flagę zajętości (22Ch bit 7), jak robi sterownik.</summary>
        public void Dsp(params byte[] bytes)
        {
            foreach (var value in bytes)
            {
                while ((Sb.In(0x0C + SoundBlaster.BasePort) & 0x80) != 0) Pump(100);
                Sb.Out(0x0C + SoundBlaster.BasePort, value);
            }
        }

        public void Dma(byte mode, int address, int length)
        {
            _dma.Out(0x0C, 0);                             // czyść przerzutnik adresu/licznika
            _dma.Out(0x0B, mode);
            _dma.Out(0x02, (byte)address);
            _dma.Out(0x02, (byte)(address >> 8));
            _dma.Out(0x03, (byte)(length - 1));
            _dma.Out(0x03, (byte)((length - 1) >> 8));
            _dma.Out(0x0A, 0x01);                          // odmaskuj kanał 1
        }

        public void Run(double seconds) => Pump((long)(Clock * seconds));

        public void Pump(long cycles)
        {
            Sb.Advance(cycles);
            int count;
            do
            {
                count = Sb.ReadSamples(_scratch);
                if (Sink is not null) for (var i = 0; i < count; i++) Sink(_scratch[i]);
            } while (count == _scratch.Length);
        }
    }

    /// <summary>Źródło bajtów dla DSP: kanał 1 z 8237 czytany z pamięci (jak w PcBus).</summary>
    private sealed class MemoryDma(Dma8237 dma, byte[] memory) : ISoundBlasterDma
    {
        public long Reads { get; private set; }

        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = 0;
            if (!dma.TryNextAddress(1, out var address, out terminalCount)) return false;
            value = memory[address];
            Reads++;
            return true;
        }
    }
}
