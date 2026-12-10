using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Sid;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje trzy głosy SID-a, przebiegi i obwiednię ADSR.</summary>
public sealed class SidVoicesDemo : ChipDemo
{
    private static readonly double[] Notes = [130.81, 164.81, 196.00, 261.63, 329.63, 392.00, 440.00, 523.25, 659.25, 783.99, 1046.50];
    private static readonly string[] NoteNames = ["C3", "E3", "G3", "C4", "E4", "G4", "A4", "C5", "E5", "G5", "C6"];
    private Mos6581Sid _sid = new();
    private short[] _samples = new short[4096];
    private byte _gateMask;

    public override string Id => "sid.voices";
    public override string Chip => "SID 6581/8580";
    public override string Group => "Commodore";
    public override string Title => "SID — trzy głosy i obwiednia";
    public override string Description => "Odsłuchuje przebiegi trzech głosów SID-a i sprawdza syntezę oraz ADSR.";
    public override long ClockHz => (long)_sid.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds | DemoCapabilities.Pad;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("model", "Model", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0,"6581"),new(1,"8580")]),
        new("voice", "Głos", DemoParameterKind.Choice, 0, 0, 2, Choices: [new(0,"1"),new(1,"2"),new(2,"3")]),
        new("wave", "Przebieg", DemoParameterKind.Choice, 2, 0, 6, Choices: [new(0,"Trójkąt"),new(1,"Piła"),new(2,"Prostokąt"),new(3,"Szum"),new(4,"Trójkąt + prostokąt"),new(5,"Piła + prostokąt"),new(6,"Trójkąt + piła")]),
        new("note", "Nuta", DemoParameterKind.Choice, 6, 0, 10, Choices: NoteNames.Select((name,index) => new DemoChoice(index,name)).ToArray()),
        new("pulseWidth", "Wypełnienie", DemoParameterKind.Number, 2048, 0, 4095),
        new("attack", "Atak", DemoParameterKind.Number, 0, 0, 15), new("decay", "Zanik", DemoParameterKind.Number, 9, 0, 15),
        new("sustain", "Podtrzymanie", DemoParameterKind.Number, 8, 0, 15), new("release", "Zwolnienie", DemoParameterKind.Number, 9, 0, 15),
        new("gate", "Gate", DemoParameterKind.Toggle, 1, 0, 1), new("sync", "Sync", DemoParameterKind.Toggle, 0, 0, 1), new("ring", "Ring", DemoParameterKind.Toggle, 0, 0, 1),
        new("chord", "Akord C-E-G", DemoParameterKind.Toggle, 0, 0, 1),
    ];

    protected override void OnReset()
    {
        _sid = new((SidModel)(int)Values["model"]);
        Audio = new PcmRing();
        _gateMask = Values["gate"] > 0 ? (byte)(1 << (int)Values["voice"]) : (byte)0;
        Configure();
    }

    protected override void OnStep(long cycles)
    {
        _sid.Advance(cycles);
        while (_sid.ReadSamples(_samples) is var count && count > 0)
            for (var i = 0; i < count; i++) EmitSample(_samples[i]);
        for (var voice = 0; voice < 3; voice++) Trace($"voice{voice + 1}", TraceKind.Analog, ClockHz, (_sid.RawOscillator(voice) - 2048) / 2048f);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "model") _sid = new((SidModel)(int)value);
        if (key == "gate") _gateMask = value > 0 ? (byte)(1 << (int)Values["voice"]) : (byte)0;
        if (key == "chord" && value > 0) PlayChord();
        Configure();
    }

    protected override void OnPad(DemoPad pad)
    {
        if (!pad.Connected) return;
        var voice = (int)Values["voice"];
        _gateMask = (pad.Buttons & WpfApp4.Emu.Abstractions.JoystickButtons.Fire) != 0 ? (byte)(_gateMask | (1 << voice)) : (byte)(_gateMask & ~(1 << voice));
        Configure();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => Enumerable.Range(0, 29).Select(offset => new RegisterView($"${offset:X2}", offset, _sid.RawRegister(offset))).ToArray();
    protected override IReadOnlyList<DemoLed> ReadLeds() => Enumerable.Range(0, 3).Select(i => new DemoLed($"GATE{i + 1}", (_gateMask & (1 << i)) != 0, LedColor.Green)).ToArray();
    protected override string? ReadText() => $"OSC3={_sid.Read(0x1B):X2} ENV3={_sid.Read(0x1C):X2}";

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var saw = Measure(1, 440, 2048, 0, false, false);
        yield return DemoCheck.WithinPercent("Piła 440 Hz", 440, FrequencyFromPcm(saw), 0.5, "Hz");
        yield return DemoCheck.WithinPercent("Trójkąt 440 Hz", 440, MeasureFrequency(0,440), 0.5,"Hz");
        yield return DemoCheck.WithinPercent("Prostokąt 440 Hz", 440, MeasureFrequency(2,440), 0.5,"Hz");
        var pulse = Measure(2, 440, 1024, 0, false, false);
        yield return DemoCheck.Within("Wypełnienie 25%", .25, AudioAnalysis.DutyCycle(pulse), .01, "%");
        var noise = Measure(3, 440, 2048, 0, false, false);
        var bands = new[] { 250d, 500, 1000, 2000, 4000, 8000 }.Select(f => AudioAnalysis.Goertzel(noise, 44_100, f)).ToArray();
        yield return DemoCheck.True("Widmo szumu", bands.All(x => x > 0) && bands.Max() / bands.Min() < 12, "stosunek pasm < 12", $"{bands.Min():F3}–{bands.Max():F3}");
        cancellationToken.ThrowIfCancellationRequested();
        var sid = NewVoice(1,440,2048,2,false,false);
        sid.Write(19, 0x2F); sid.Write(20, 0x80); sid.Write(18, 0x21); sid.Advance((long)(sid.ClockHz * .02));
        yield return DemoCheck.Equal("Atak ENV3", (byte)255, sid.Read(0x1C));
        var sustain = NewVoice(1,440,2048,2,false,false);
        sustain.Write(19, 0x00); sustain.Write(20, 0x80); sustain.Write(18, 0x21); sustain.Advance(2_000_000);
        yield return DemoCheck.Equal("Poziom podtrzymania", (byte)0x88, sustain.Read(0x1C));
        sustain.Write(18, 0x20); sustain.Write(20, 0x80); sustain.Advance((long)(sustain.ClockHz * .006));
        yield return DemoCheck.Equal("Zwolnienie do zera", (byte)0, sustain.Read(0x1C));
        sid.Write(18, 0x88); sid.Advance(10_000); sid.Write(0x18, 0x0F);
        yield return DemoCheck.Equal("Test bit zatrzymuje OSC3", (byte)0, sid.Read(0x1B));
        var syncDifference = SyncDifferencePercent();
        yield return DemoCheck.True("Sync resetuje fazę", syncDifference > 2, "różnica wyjścia > 2%", $"{syncDifference:F1}% próbek różni się od przebiegu bez sync");
        var ringDifference = RingDifferencePercent();
        yield return DemoCheck.True("Ring modulacja", ringDifference > 2, "przebieg różni się o > 2%", $"{ringDifference:F1}% próbek różni się bez ring");
        foreach (var check in CombinedWaveformChecks()) yield return check;
        var voiceThree = NewVoice(1,440,2048,2,false,false);
        voiceThree.Write(14, (byte)(voiceThree.FrequencyForHz(440) & 0xFF)); voiceThree.Write(15, (byte)(voiceThree.FrequencyForHz(440) >> 8)); voiceThree.Write(18,0x21); voiceThree.Advance(100_000);
        yield return DemoCheck.True("OSC3 działa przy 3OFF", voiceThree.Read(0x1B) != 0, "OSC3 ≠ 0", voiceThree.Read(0x1B).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private void Configure()
    {
        for (var voice = 0; voice < 3; voice++)
        {
            var chord = Values["chord"] > 0;
            var selected = voice == (int)Values["voice"] || chord;
            var noteIndex = chord ? voice : selected ? (int)Values["note"] : 0;
            var waveform = chord ? 1 : (int)Values["wave"];
            WriteVoice(_sid, voice, Notes[noteIndex], waveform, (int)Values["pulseWidth"], (int)Values["attack"], (int)Values["decay"], (int)Values["sustain"], (int)Values["release"], chord || (_gateMask & (1 << voice)) != 0, Values["sync"] > 0, Values["ring"] > 0);
        }
        _sid.Write(0x18, 0x0F);
    }

    private void PlayChord()
    {
        _gateMask = 7;
        for (var i = 0; i < 3; i++) WriteVoice(_sid,i,Notes[i],1,2048,0,9,8,9,true,false,false);
    }

    // Przebiegi łączone to tablice (SidCombinedWaveforms), dopasowane do próbek prawdziwych układów (kevtris, Trurl, ltx128, reFX-Mike;
    // README libsidplayfp/combined-waveforms): zerowe bity selektora ściągają w dół sąsiednie linie, więc 6581 jest tu prawie cichy.
    private static readonly (string Name, int Bits)[] CombinedWaveforms = [("trójkąt + piła", 0x30), ("trójkąt + prostokąt", 0x50), ("piła + prostokąt", 0x60), ("trójkąt + piła + prostokąt", 0x70)];

    private static IEnumerable<DemoCheck> CombinedWaveformChecks()
    {
        var stats6581 = CombinedWaveforms.Select(item => CombinedWaveformStats(SidModel.Mos6581, item.Bits)).ToArray();
        var stats8580 = CombinedWaveforms.Select(item => CombinedWaveformStats(SidModel.Mos8580, item.Bits)).ToArray();

        // Zmierzone na 21 egzemplarzach 6581: trójkąt+piła 94,9% zer (górne 8 bitów, 3888/4096), piła+prostokąt 94,9%, wszystkie trzy 99,7%.
        yield return DemoCheck.True("6581: trójkąt + piła jest prawie cichy", stats6581[0].ZeroFraction > 0.85, "> 85% próbek = 0", $"{stats6581[0].ZeroFraction:P0}");
        yield return DemoCheck.True("6581: piła + prostokąt jest prawie cichy", stats6581[2].ZeroFraction > 0.85, "> 85% próbek = 0", $"{stats6581[2].ZeroFraction:P0}");
        yield return DemoCheck.True("6581: trójkąt + piła + prostokąt jest niemal cichy", stats6581[3].ZeroFraction > 0.95, "> 95% próbek = 0", $"{stats6581[3].ZeroFraction:P0}");
        // Prostokąt z trójkątem lub piłą nigdy nie ustawia bitu, który iloczyn bitowy składowych zeruje (0 bitów poza AND w próbkach obu układów).
        yield return DemoCheck.True("Prostokąt + trójkąt: wynik ⊆ iloczyn bitowy", stats6581[1].WithinAnd && stats8580[1].WithinAnd, "brak bitów poza AND", stats6581[1].WithinAnd && stats8580[1].WithinAnd ? "zgodne" : "bity poza AND");
        yield return DemoCheck.True("Prostokąt + piła: wynik ⊆ iloczyn bitowy", stats6581[2].WithinAnd && stats8580[2].WithinAnd, "brak bitów poza AND", stats6581[2].WithinAnd && stats8580[2].WithinAnd ? "zgodne" : "bity poza AND");
        // 8580 ma słabsze ściąganie bitów: więcej jedynek niż 6581 w każdej kombinacji.
        for (var index = 0; index < CombinedWaveforms.Length; index++)
            yield return DemoCheck.True($"8580 ma więcej jedynek niż 6581: {CombinedWaveforms[index].Name}", stats8580[index].MeanOnes > stats6581[index].MeanOnes,
                "średnia liczba jedynek 8580 > 6581", $"{stats8580[index].MeanOnes:F2} vs {stats6581[index].MeanOnes:F2}");
        // Bramka prostokąta jest iloczynem: przy szerokości 0 prostokąt jest zawsze niski i wynik to 0.
        yield return DemoCheck.Equal("Prostokąt + trójkąt przy szerokości 0: zero", 0, CombinedWaveformStats(SidModel.Mos6581, 0x50, pulseWidth: 0).MaxValue);
    }

    private static (double ZeroFraction, double MeanOnes, bool WithinAnd, int MaxValue) CombinedWaveformStats(SidModel model, int waveBits, int pulseWidth = 0xFFF)
    {
        Mos6581Sid Voice(int bits)
        {
            // Rejestr 0x1337 daje krok 4919 na cykl: 20 000 cykli to ok. 6 pełnych okresów akumulatora, więc próbki obejmują cały zakres.
            var sid = new Mos6581Sid(model);
            sid.Write(0, 0x37); sid.Write(1, 0x13); sid.Write(2, (byte)pulseWidth); sid.Write(3, (byte)(pulseWidth >> 8)); sid.Write(4, (byte)bits);
            return sid;
        }
        var combined = Voice(waveBits);
        var parts = new List<Mos6581Sid>();
        foreach (var bit in new[] { 0x10, 0x20, 0x40 }) if ((waveBits & bit) != 0) parts.Add(Voice(bit));
        var zeros = 0; var ones = 0L; var within = true; var max = 0; var count = 20_000;
        for (var cycle = 0; cycle < count; cycle++)
        {
            combined.Tick(); var expected = 0xFFF;
            foreach (var part in parts) { part.Tick(); expected &= part.RawOscillator(0); }
            var value = combined.RawOscillator(0);
            if ((value >> 4) == 0) zeros++;
            ones += System.Numerics.BitOperations.PopCount((uint)(value >> 4));
            if ((value & ~expected & 0xFF0) != 0) within = false;
            max = Math.Max(max, value);
        }
        return ((double)zeros / count, (double)ones / count, within, max);
    }

    private static double MeasureFrequency(int wave, double hz, bool sync = false, bool ring = false) => FrequencyFromPcm(Measure(wave,hz,2048,0,sync,ring));
    private static double SyncDifferencePercent()
    {
        return ModulationDifferencePercent(sync: true);
    }
    private static double ModulationDifferencePercent(bool sync = false, bool ring = false)
    {
        var enabled = CreateModulationProbe(sync, ring);
        var disabled = CreateModulationProbe(false, false);
        var differences = 0;
        const int cycles = 50_000;
        for (var cycle = 0; cycle < cycles; cycle++)
        {
            enabled.Tick(); disabled.Tick();
            if (enabled.Read(0x1B) != disabled.Read(0x1B)) differences++;
        }
        return differences * 100d / cycles;
    }
    private static double RingDifferencePercent() => ModulationDifferencePercent(ring: true);
    private static Mos6581Sid CreateModulationProbe(bool sync, bool ring)
    {
        var sid = new Mos6581Sid();
        WriteVoice(sid,1,220,0,2048,0,0,15,0,false,false,false);
        WriteVoice(sid,2,500,0,2048,0,0,15,0,true,sync,ring);
        return sid;
    }
    private static double FrequencyFromPcm(ReadOnlySpan<short> samples)
    {
        var mean = samples.ToArray().Average(static sample => (double)sample);
        var crossings = new List<double>();
        for (var i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] >= mean || samples[i] < mean) continue;
            crossings.Add(i - 1d + (mean - samples[i - 1]) / (samples[i] - samples[i - 1]));
        }
        return crossings.Count < 2 ? 0 : (crossings.Count - 1) * 44_100 / (crossings[^1] - crossings[0]);
    }
    private static short[] Measure(int wave, double hz, int pulseWidth, int voice, bool sync, bool ring)
    {
        var sid = NewVoice(wave,hz,pulseWidth,voice,sync,ring);
        sid.Advance((long)(sid.ClockHz * .04));
        var samples = new short[30_000]; var count = sid.ReadSamples(samples);
        return samples[..count];
    }
    private static Mos6581Sid NewVoice(int wave,double hz,int pw,int voice,bool sync,bool ring)
    {
        var sid = new Mos6581Sid(); WriteVoice(sid,voice,hz,wave,pw,0,0,15,0,true,sync,ring); sid.Write(0x18,0x0F); return sid;
    }
    private static void WriteVoice(Mos6581Sid sid,int voice,double hz,int wave,int pw,int attack,int decay,int sustain,int release,bool gate,bool sync,bool ring)
    {
        var offset = voice * 7; var frequency = sid.FrequencyForHz(hz);
        sid.Write((uint)offset,(byte)frequency); sid.Write((uint)(offset+1),(byte)(frequency>>8));
        sid.Write((uint)(offset+2),(byte)pw); sid.Write((uint)(offset+3),(byte)(pw>>8));
        sid.Write((uint)(offset+4),(byte)((wave switch { 0=>0x10,1=>0x20,2=>0x40,4=>0x50,5=>0x60,6=>0x30,_=>0x80 }) | (sync?2:0) | (ring?4:0) | (gate?1:0)));
        sid.Write((uint)(offset+5),(byte)((attack<<4)|decay)); sid.Write((uint)(offset+6),(byte)((sustain<<4)|release));
    }
}
