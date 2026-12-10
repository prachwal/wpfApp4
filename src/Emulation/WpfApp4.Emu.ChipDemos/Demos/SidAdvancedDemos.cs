using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje filtr wielotrybowy SID-a i odpowiedź rezonansu.</summary>
public sealed class SidFilterDemo : ChipDemo
{
    private Mos6581Sid _sid = new();
    private short[] _buffer = new short[4096];
    public override string Id => "sid.filter";
    public override string Chip => "SID 6581/8580";
    public override string Group => "Commodore";
    public override string Title => "SID — filtr i rezonans";
    public override string Description => "Porównuje charakterystykę LP, BP i HP filtra SID-a oraz wpływ rezonansu.";
    public override long ClockHz => (long)_sid.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Pad | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("model","Model",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"6581"),new(1,"8580")]),
        new("mode","Tryb",DemoParameterKind.Choice,0,0,3,Choices:[new(0,"LP"),new(1,"BP"),new(2,"HP"),new(3,"Notch")]),
        new("cutoff","Odcięcie FC",DemoParameterKind.Number,256,0,2047),
        new("resonance","Rezonans",DemoParameterKind.Number,0,0,15),
        new("source","Źródło",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"Piła 110 Hz"),new(1,"Trójkąt 5 kHz")]),
        new("route","Głos 1 przez filtr",DemoParameterKind.Toggle,1,0,1),
    ];
    protected override void OnReset() { _sid = CreateConfiguredSid(); Audio = new PcmRing(); }
    protected override void OnStep(long cycles) { _sid.Advance(cycles); while (true) { var count = _sid.ReadSamples(_buffer); if (count == 0) break; for (var i = 0; i < count; i++) EmitSample(_buffer[i]); } }
    protected override void OnParameterChanged(string key, double value) => _sid = CreateConfiguredSid();
    protected override void OnPad(DemoPad pad) { if (pad.Connected) { SetParameter("cutoff", Math.Round((pad.X + 1) * 1023.5)); SetParameter("resonance", Math.Round((pad.Y + 1) * 7.5)); } }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => Enumerable.Range(0x15, 4).Select(offset => new RegisterView($"${offset:X2}", offset, _sid.RawRegister(offset))).ToArray();
    protected override string? ReadText() => $"fc ≈ {SidFilterCurve.CutoffHz(_sid.Model, _sid.RawRegister(0x16) << 3 | (_sid.RawRegister(0x15) & 7)):F0} Hz";

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("lphp", "Dolnoprzepustowy i górnoprzepustowy", "LP tłumi 5 kHz i przepuszcza 100 Hz, HP odwrotnie; rezonans podbija częstotliwość odcięcia.", new Dictionary<string, double> { ["model"] = 0, ["mode"] = 0, ["source"] = 0 }, ["mode", "cutoff", "resonance"]),
        new("bp", "Pasmowy (BP)", "BP przepuszcza pasmo wokół fc, a tłumi tony 8× poniżej i 8× powyżej.", new Dictionary<string, double> { ["model"] = 0, ["mode"] = 1, ["cutoff"] = 256, ["source"] = 1 }, ["mode", "cutoff"]),
        new("models", "6581 kontra 8580", "Ta sama wartość FC daje różne odcięcie w obu modelach: 6581 jest nieliniowy i niższy, 8580 prawie liniowy.", new Dictionary<string, double> { ["model"] = 1, ["mode"] = 0, ["cutoff"] = 256, ["source"] = 1 }, ["model", "cutoff"]),
    ];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "lphp" => LowAndHighPassChecks(cancellationToken),
        "bp" => BandPassChecks(cancellationToken),
        "models" => ModelChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> BandPassChecks(CancellationToken cancellationToken)
    {
        // BP (bit 0x20 w $18) przy fc ≈ 1 kHz: ton w paśmie kontra tony 8× poniżej i powyżej.
        double Gain(int hz) => AudioAnalysis.Db(ToneRms(SidModel.Mos8580, 256, hz, 2, 0, true), ToneRms(SidModel.Mos8580, 256, hz, 2, 0, false));
        var fc = SidFilterCurve.CutoffHz(SidModel.Mos8580, 256);
        var low = Gain((int)(fc / 8)); var centre = Gain((int)fc); var high = Gain((int)(fc * 8));
        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.True("BP: pasmo środkowe silniejsze niż fc/8", centre - low >= 6, "różnica ≥ 6 dB", $"fc={fc:F0} Hz: {centre:F1} dB kontra {low:F1} dB");
        yield return DemoCheck.True("BP: pasmo środkowe silniejsze niż 8·fc", centre - high >= 3, "różnica ≥ 3 dB", $"fc={fc:F0} Hz: {low:F1} / {centre:F1} / {high:F1} dB (fc/8, fc, 8·fc)");
    }

    private static IEnumerable<DemoCheck> ModelChecks(CancellationToken cancellationToken)
    {
        double Lp5k(SidModel model) => AudioAnalysis.Db(ToneRms(model, 256, 5000, 1, 0, true), ToneRms(model, 256, 5000, 1, 0, false));
        var old = Lp5k(SidModel.Mos6581); var recent = Lp5k(SidModel.Mos8580);
        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.True("FC = 256: 6581 i 8580 inaczej tłumią 5 kHz", Math.Abs(old - recent) >= 3, "różnica ≥ 3 dB", $"6581 {old:F1} dB, 8580 {recent:F1} dB");
        var cutoff6581 = SidFilterCurve.CutoffHz(SidModel.Mos6581, 256); var cutoff8580 = SidFilterCurve.CutoffHz(SidModel.Mos8580, 256);
        yield return DemoCheck.True("Wyższe odcięcie przepuszcza więcej 5 kHz", (cutoff6581 > cutoff8580) == (old > recent), "kolejność odcięć = kolejność poziomów", $"fc 6581 {cutoff6581:F0} Hz, 8580 {cutoff8580:F0} Hz");
    }

    private static IEnumerable<DemoCheck> LowAndHighPassChecks(CancellationToken cancellationToken)
    {
        var lowPassHigh = ToneRms(SidModel.Mos6581, 500, 5000, 1, 0, true);
        var lowPassHighOpen = ToneRms(SidModel.Mos6581, 500, 5000, 1, 0, false);
        yield return DemoCheck.True("LP tłumi 5 kHz", AudioAnalysis.Db(lowPassHigh, lowPassHighOpen) <= -12, "tłumienie ≥ 12 dB", $"{AudioAnalysis.Db(lowPassHigh, lowPassHighOpen):F1} dB");
        var lowPassLow = ToneRms(SidModel.Mos6581, 500, 100, 1, 0, true);
        var lowPassLowOpen = ToneRms(SidModel.Mos6581, 500, 100, 1, 0, false);
        yield return DemoCheck.True("LP przepuszcza 100 Hz", AudioAnalysis.Db(lowPassLow, lowPassLowOpen) >= -3, "strata ≤ 3 dB", $"{AudioAnalysis.Db(lowPassLow, lowPassLowOpen):F1} dB");
        var highPassLow = ToneRms(SidModel.Mos6581, 600, 100, 4, 0, true);
        var highPassLowOpen = ToneRms(SidModel.Mos6581, 600, 100, 4, 0, false);
        yield return DemoCheck.True("HP tłumi 100 Hz", AudioAnalysis.Db(highPassLow, highPassLowOpen) <= -12, "tłumienie ≥ 12 dB", $"{AudioAnalysis.Db(highPassLow, highPassLowOpen):F1} dB");
        var highPassHigh = ToneRms(SidModel.Mos6581, 500, 5000, 4, 0, true);
        var highPassHighOpen = ToneRms(SidModel.Mos6581, 500, 5000, 4, 0, false);
        yield return DemoCheck.True("HP przepuszcza 5 kHz", AudioAnalysis.Db(highPassHigh, highPassHighOpen) >= -3, "strata ≤ 3 dB", $"{AudioAnalysis.Db(highPassHigh, highPassHighOpen):F1} dB");
        var resonance0 = ToneGoertzel(SidModel.Mos6581, 256, 500, 2, 0);
        var resonance15 = ToneGoertzel(SidModel.Mos6581, 256, 500, 2, 15);
        yield return DemoCheck.True("Rezonans podbija fc", AudioAnalysis.Db(resonance15, resonance0) >= 6, "wzrost ≥ 6 dB", $"{AudioAnalysis.Db(resonance15, resonance0):F1} dB");
        var monotonic = Enumerable.Range(0, 5).Select(i => SidFilterCurve.CutoffHz(SidModel.Mos6581, i * 511)).ToArray();
        yield return DemoCheck.True("FC jest monotoniczne", monotonic.Zip(monotonic.Skip(1)).All(static pair => pair.First < pair.Second), "5 rosnących punktów", string.Join(", ", monotonic.Select(static x => x.ToString("F0", System.Globalization.CultureInfo.InvariantCulture))));
        var curvesDiffer = Math.Abs(SidFilterCurve.CutoffHz(SidModel.Mos6581, 1024) - SidFilterCurve.CutoffHz(SidModel.Mos8580, 1024));
        yield return DemoCheck.True("Krzywe modeli różnią się", curvesDiffer > 1000, "różnica > 1 kHz", $"{curvesDiffer:F0} Hz");
        var voice3Open = VoiceThreeRms(false);
        var voice3Off = VoiceThreeRms(true);
        yield return DemoCheck.True("3OFF wycisza głos poza filtrem", voice3Off < voice3Open / 10, "RMS AC spada ≥ 20 dB", $"{AudioAnalysis.Db(voice3Off, voice3Open):F1} dB");
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static double ToneRms(SidModel model, int cutoff, int hz, int mode, int resonance, bool route)
    {
        var sid = NewSid(model, mode switch { 1 => 0x10, 2 => 0x20, 4 => 0x40, _ => 0 }, cutoff, resonance, route, hz);
        sid.Advance(250_000); var warm = new short[4096]; sid.ReadSamples(warm);
        sid.Advance(250_000); var samples = new short[8192]; var count = sid.ReadSamples(samples);
        return AcRms(samples.AsSpan(0,count));
    }
    private static double ToneGoertzel(SidModel model,int cutoff,int hz,int mode,int resonance)
    {
        var sid=NewSid(model,mode switch { 2=>0x20,_=>0 },cutoff,resonance,true,hz);
        sid.Advance(250_000); var warm=new short[4096]; sid.ReadSamples(warm);
        sid.Advance(250_000); var samples=new short[8192]; var count=sid.ReadSamples(samples);
        return AudioAnalysis.Goertzel(samples.AsSpan(0,count),44_100,hz);
    }
    private static double AcRms(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0;
        var mean = samples.ToArray().Average(static value => (double)value);
        return Math.Sqrt(samples.ToArray().Average(value => Math.Pow(value - mean, 2))) / 32767;
    }
    private static double VoiceThreeRms(bool off)
    {
        var sid = new Mos6581Sid();
        var freq = sid.FrequencyForHz(440); sid.Write(14,(byte)freq); sid.Write(15,(byte)(freq>>8)); sid.Write(19,0); sid.Write(20,0xF0); sid.Write(18,0x21);
        sid.Write(0x18,(byte)(0x0F|(off?0x80:0))); sid.Advance(200_000);
        var samples = new short[8192]; var count=sid.ReadSamples(samples); return AcRms(samples.AsSpan(0,count));
    }
    private static Mos6581Sid NewSid(SidModel model,int mode,int cutoff,int resonance,bool route,int hz)
    {
        var sid = new Mos6581Sid(model); var freq=sid.FrequencyForHz(hz); sid.Write(0,(byte)freq); sid.Write(1,(byte)(freq>>8)); sid.Write(5,0); sid.Write(6,0xF0); sid.Write(4,(byte)(hz<300?0x21:0x11));
        sid.Write(0x15,(byte)(cutoff&7)); sid.Write(0x16,(byte)(cutoff>>3)); sid.Write(0x17,(byte)((resonance<<4)|(route?1:0))); sid.Write(0x18,(byte)(mode|0x0F)); return sid;
    }
    private Mos6581Sid CreateConfiguredSid() => NewSid((SidModel)(int)Values["model"], ModeFor((int)Values["mode"]), (int)Values["cutoff"], (int)Values["resonance"], Values["route"] > 0, Values["source"] > 0 ? 5000 : 110);
    private static int ModeFor(int mode) => mode switch { 0 => 0x10, 1 => 0x20, 2 => 0x40, _ => 0x50 };
}

/// <summary>Pokazuje efekt digi przez zapisy rejestru głośności i różnice SID 6581/8580.</summary>
public sealed class SidDigiDemo : ChipDemo
{
    private Mos6581Sid _sid = new();
    private long _sampleCycles;
    private int _samplePosition;
    public override string Id => "sid.digi";
    public override string Chip => "SID 6581/8580";
    public override string Group => "Commodore";
    public override string Title => "SID — sample przez rejestr głośności";
    public override string Description => "Odtwarza tablicę próbek przez rejestr głośności i porównuje modele SID-a.";
    public override long ClockHz => (long)_sid.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers;
    public override IReadOnlyList<DemoParameter> Parameters => [new("model","Model",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"6581"),new(1,"8580")]),new("sampleHz","Częstotliwość próbkowania",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"4000 Hz"),new(1,"8000 Hz")])];
    protected override void OnReset() { _sid = new((SidModel)(int)Values["model"]); _sampleCycles = 0; _samplePosition = 0; _sid.Write(0x18,0); Audio = new PcmRing(); }
    protected override void OnParameterChanged(string key,double value) { _sid = new((SidModel)(int)Values["model"]); _sampleCycles = 0; _samplePosition = 0; _sid.Write(0x18,0); }
    protected override void OnStep(long cycles)
    {
        var rate = Values["sampleHz"] == 0 ? 4000 : 8000;
        var cyclesPerSample = (long)(ClockHz / rate);
        var remaining = cycles;
        while (remaining > 0)
        {
            var untilWrite = cyclesPerSample - _sampleCycles;
            var step = Math.Min(remaining, untilWrite);
            _sid.Advance(step);
            remaining -= step;
            _sampleCycles += step;
            if (_sampleCycles == cyclesPerSample) { _sampleCycles = 0; _sid.Write(0x18,(byte)((_samplePosition++ & 4) == 0 ? 0 : 15)); }
        }
        var buffer=new short[2048]; while(true) { var count=_sid.ReadSamples(buffer); if(count==0) break; for(var i=0;i<count;i++) EmitSample(buffer[i]); }
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("Volume",0x18,_sid.RawRegister(0x18))];
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)
    {
        var old = PlayDigi(SidModel.Mos6581,4000); var clean=PlayDigi(SidModel.Mos8580,4000);
        yield return DemoCheck.WithinPercent("Digi 6581",500,old.Frequency,1,"Hz");
        yield return DemoCheck.True("Digi 6581 słyszalne",old.Rms>.05,"RMS > 0,05",$"{old.Rms:F3}");
        yield return DemoCheck.True("Digi 8580 wytłumione",AudioAnalysis.Db(clean.Rms,old.Rms)<=-20,"RMS niższe ≥ 20 dB",$"{AudioAnalysis.Db(clean.Rms,old.Rms):F1} dB");
        cancellationToken.ThrowIfCancellationRequested();
    }
    private static (double Frequency,double Rms) PlayDigi(SidModel model,int rate)
    {
        var sid=new Mos6581Sid(model); var count=rate/2; var cycles=(long)(sid.ClockHz/rate);
        for(var i=0;i<count;i++) { sid.Write(0x18,(byte)((i&4)==0?0:15)); sid.Advance(cycles); }
        var samples=new short[8192]; var read=sid.ReadSamples(samples); var pcm=samples.AsSpan(0,read);
        var candidates=Enumerable.Range(450,101).Select(static x=>(double)x).ToArray();
        return (AudioAnalysis.DominantFrequency(pcm,44_100,candidates),AudioAnalysis.Rms(pcm));
    }
}

/// <summary>Pokazuje konwersję X/Y pada do rejestrów POTX/POTY SID-a.</summary>
public sealed class SidPotsDemo : ChipDemo
{
    private Mos6581Sid _sid = new();
    public override string Id => "sid.pots";
    public override string Chip => "SID 6581/8580";
    public override string Group => "Commodore";
    public override string Title => "SID — potencjometry z pada";
    public override string Description => "Mapuje gałki pada na rejestry POTX i POTY z 8-bitowym próbkowaniem SID-a.";
    public override long ClockHz => (long)_sid.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Leds | DemoCapabilities.Pad;
    protected override void OnReset() => _sid = new();
    protected override void OnStep(long cycles) => _sid.Advance(cycles);
    protected override void OnPad(DemoPad pad) { if (pad.Connected) _sid.SetPotentiometerInput(ToPot(pad.X),ToPot(pad.Y)); }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("POTX",0x19,_sid.Read(0x19)),new("POTY",0x1A,_sid.Read(0x1A))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("X",_sid.Read(0x19)>127,LedColor.Green),new("Y",_sid.Read(0x1A)>127,LedColor.Green)];
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("pad", "Gałki pada → POTX/POTY", "Wychylenie gałek pada (lewo, prawy dół) daje na POTX/POTY wartości 0 i 255 po próbkowaniu.", null, []),
        new("points", "Punkty pomiarowe", "Trzy ustawienia wejść potencjometrów (lewo, góra, prawy dół) czytane przez rejestry 19h/1Ah.", null, []),
        new("none", "Brak wejścia", "Bez potencjometrów POTX i POTY zwracają FF.", null, []),
    ];
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)=>RunAllScenarioChecks(values,cancellationToken);
    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId,IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)=>scenarioId switch
    {
        "pad"=>PadChecks(cancellationToken),
        "points"=>PointChecks(cancellationToken),
        "none"=>NoInputChecks(cancellationToken),
        _=>throw new KeyNotFoundException(scenarioId),
    };
    private static IEnumerable<DemoCheck> PadChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var demo = new SidPotsDemo();
        demo.SetPad(new DemoPad(true, default, -1, 1));
        demo.Step(512);
        var pots = demo.ReadRegisters().Select(static register => register.Value).ToArray();
        yield return DemoCheck.True("Gałki pada: POTX = 0, POTY = 255", pots.SequenceEqual(new byte[] { 0, 255 }), "00 / FF", $"{pots[0]:X2} / {pots[1]:X2}");
    }
    private static IEnumerable<DemoCheck> PointChecks(CancellationToken cancellationToken)
    {
        foreach(var point in new[]{(-1d,0d,128), (0d,-1d,128), (1d,1d,255)})
        {
            cancellationToken.ThrowIfCancellationRequested(); var sid=new Mos6581Sid(); sid.SetPotentiometerInput(ToPot(point.Item1),ToPot(point.Item2)); sid.Advance(512);
            yield return DemoCheck.Equal($"POTX dla {point.Item1}",(byte)ToPot(point.Item1),sid.Read(0x19));
            yield return DemoCheck.Equal($"POTY dla {point.Item2}",(byte)ToPot(point.Item2),sid.Read(0x1A));
        }
    }
    private static IEnumerable<DemoCheck> NoInputChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.Equal("Bez wejścia — POTX",(byte)0xFF,new Mos6581Sid().Read(0x19));
        yield return DemoCheck.Equal("Bez wejścia — POTY",(byte)0xFF,new Mos6581Sid().Read(0x1A));
    }
    private static byte ToPot(double axis) => (byte)Math.Clamp(Math.Round((axis+1)*127.5),0,255);
}
