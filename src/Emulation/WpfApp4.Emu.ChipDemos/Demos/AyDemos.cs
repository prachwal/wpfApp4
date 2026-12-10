using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.ChipDemos.Demos;

internal static class AyDemoHelpers
{
    public static short[] CaptureTone(int period, int seconds = 1)
    {
        var ay = new Ay38910();
        var pcm = new PcmRing();
        ay.AttachOutput(pcm);
        ay.WriteRegister(0, (byte)period);
        ay.WriteRegister(1, (byte)(period >> 8));
        ay.WriteRegister(7, 0x3E);
        ay.WriteRegister(8, 15);
        ay.Advance((long)ay.ClockHz * seconds);
        var samples = new short[Math.Min(pcm.Count, 16_384)];
        var count = pcm.Read(samples);
        return samples[..count];
    }

    public static int ExpectedEnvelopeLevel(int shape, int progress, int maximum)
    {
        var length = maximum + 1;
        var attack = (shape & 4) != 0;
        var continuing = (shape & 8) != 0;
        var alternate = (shape & 2) != 0;
        var hold = (shape & 1) != 0;
        if (!continuing) return progress >= length ? 0 : attack ? progress : maximum - progress;
        if (!hold && alternate && shape is 10 or 14)
        {
            // Datasheet: kształty 10 i 14 to rampa przez 16 (YM: 32) kroków w jedną stronę i tyle samo z powrotem.
            var phase = progress % (2 * length);
            if (phase < length) return attack ? phase : maximum - phase;
            return attack ? maximum - (phase - length) : phase - length;
        }
        if (!hold) return attack ? progress % length : maximum - (progress % length);
        if (shape is 11 or 13) return progress >= length ? maximum : attack ? progress : maximum - progress;
        if (shape == 15) return progress >= length ? 0 : progress;
        return progress >= length ? 0 : maximum - progress;
    }

    public static double AcRms(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0;
        var values = samples.ToArray();
        var mean = values.Average(static sample => (double)sample);
        return Math.Sqrt(values.Average(sample => Math.Pow(sample - mean, 2))) / 32767;
    }
}

/// <summary>Pokazuje trzy generatory tonu, szum i mikser PSG AY/YM.</summary>
public sealed class AyTonesDemo : ChipDemo
{
    private Ay38910 _ay = new();
    // Wyjście układu to osobny pierścień: demo przepisuje z niego próbki do Audio przez EmitSample (ten sam pierścień = pętla bez końca).
    private PcmRing _pcm = new();
    private short[] _buffer = new short[4096];
    public override string Id => "ay8910.tones";
    public override string Chip => "AY-3-8910 / YM2149";
    public override string Group => "MSX / Amstrad CPC";
    public override string Title => "AY-3-8910 — tony, szum i mikser";
    public override string Description => "Pozwala odsłuchać tony trzech kanałów, szum i logarytmiczną regulację głośności.";
    public override long ClockHz => Ay38910.DefaultClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("variant","Wariant",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"AY-3-8910"),new(1,"YM2149")]),
        new("channel","Kanał",DemoParameterKind.Choice,0,0,2,Choices:[new(0,"A"),new(1,"B"),new(2,"C")]),
        new("period","Okres tonu",DemoParameterKind.Number,254,1,4095),
        new("volume","Głośność",DemoParameterKind.Number,15,0,15),
        new("tone","Ton",DemoParameterKind.Toggle,1,0,1),
        new("noise","Szum",DemoParameterKind.Toggle,0,0,1),
        new("noisePeriod","Okres szumu",DemoParameterKind.Number,1,1,31),
    ];
    protected override void OnReset() { _ay = new(variant:(AyVariant)(int)Values["variant"]); Audio = new PcmRing(); _pcm = new PcmRing(); _ay.AttachOutput(_pcm); Configure(); }
    protected override void OnParameterChanged(string key,double value)
    {
        if (key == "variant") { _ay = new(variant:(AyVariant)(int)value); _pcm = new PcmRing(); _ay.AttachOutput(_pcm); }
        Configure();
    }
    protected override void OnStep(long cycles)
    {
        _ay.Advance(cycles);
        while (true) { var count = _pcm.Read(_buffer); if (count == 0) break; for (var i=0;i<count;i++) EmitSample(_buffer[i]); }
        for (var channel=0;channel<3;channel++) Trace($"kanał-{(char)('A'+channel)}",TraceKind.Analog,ClockHz,_ay.ChannelOutput(channel)/32767f);
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => Enumerable.Range(0,16).Select(index=>new RegisterView($"R{index:X2}",index,_ay.ReadRegister(index))).ToArray();
    protected override IReadOnlyList<DemoLed> ReadLeds() => Enumerable.Range(0,3).Select(index=>new DemoLed($"Kanał {(char)('A'+index)}",_ay.ChannelOutput(index)!=0,LedColor.Green)).ToArray();
    private void Configure()
    {
        var channel=(int)Values["channel"]; var mixer=0x3F;
        if (Values["tone"]>0) mixer &= ~(1<<channel);
        if (Values["noise"]>0) mixer &= ~(1<<(channel+3));
        _ay.WriteRegister(7,(byte)mixer);
        _ay.WriteRegister(6,(byte)Values["noisePeriod"]);
        _ay.WriteRegister(8+channel,(byte)Values["volume"]);
        _ay.WriteRegister(channel*2,(byte)Values["period"]);
        _ay.WriteRegister(channel*2+1,(byte)((int)Values["period"]>>8));
    }
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)
    {
        foreach(var period in new[]{50,254,4000})
        {
            cancellationToken.ThrowIfCancellationRequested();
            var samples=AyDemoHelpers.CaptureTone(period);
            yield return DemoCheck.WithinPercent($"Ton TP={period}",Ay38910.DefaultClockHz/(16d*period),AudioAnalysis.ZeroCrossingFrequency(samples,44_100),.5,"Hz");
        }
        var duty=AyDemoHelpers.CaptureTone(254);
        yield return DemoCheck.Within("Wypełnienie tonu",.5,AudioAnalysis.DutyCycle(duty),.01,"%");
        var muted = new Ay38910(); var mutedPcm=new PcmRing(); muted.AttachOutput(mutedPcm); muted.WriteRegister(7,0x3F); muted.WriteRegister(8,15); muted.Advance(Ay38910.DefaultClockHz/4);
        var mutedSamples=new short[mutedPcm.Count]; mutedPcm.Read(mutedSamples);
        yield return DemoCheck.True("Mikser wycisza zmienną składową",AyDemoHelpers.AcRms(mutedSamples)<.005,"AC RMS < 0,5%",$"{AyDemoHelpers.AcRms(mutedSamples):F4}");
        var noise = new Ay38910(); var noisePcm=new PcmRing(); noise.AttachOutput(noisePcm); noise.WriteRegister(7,0x37); noise.WriteRegister(6,1); noise.WriteRegister(8,15); noise.Advance(Ay38910.DefaultClockHz/2);
        var noiseSamples=new short[Math.Min(noisePcm.Count,16_384)]; var noiseCount=noisePcm.Read(noiseSamples); var bands=new[]{500d,1500,3500,7000}.Select(f=>AudioAnalysis.Goertzel(noiseSamples.AsSpan(0,noiseCount),44_100,f)).ToArray();
        yield return DemoCheck.True("Widmo szumu w 4 pasmach",bands.All(static level=>level>0)&&bands.Max()/bands.Min()<8,"różnica ≤ 18 dB",$"{bands.Min():F3}–{bands.Max():F3}");
        var volume15 = VolumeLevel(15); var volume13=VolumeLevel(13);
        yield return DemoCheck.Within("Głośność 15→13",-6,AudioAnalysis.Db(volume13,volume15),1,"dB");
        foreach (var check in MixerChecks(cancellationToken)) yield return check;
        byte? portOutput=null; var ports=new Ay38910(); ports.PortAOutput+=value=>portOutput=value; ports.WriteRegister(7,0x40); ports.WriteRegister(14,0x55);
        yield return DemoCheck.Equal("R14 wyjściem",(byte)0x55,portOutput??0);
        ports.PortAInput=0xA5; ports.WriteRegister(7,0x00);
        yield return DemoCheck.Equal("R14 wejściem",(byte)0xA5,ports.ReadRegister(14));
    }
    // R7: bity 0–2 wyłączają ton A/B/C, bity 3–5 wyłączają szum A/B/C (datasheet AY-3-8910, rejestr 7). Kanał z wyłączonym tonem i szumem daje stały poziom.
    private static int OutputToggles(int channel, int mixer)
    {
        var ay = new Ay38910();
        ay.WriteRegister(7, (byte)mixer); ay.WriteRegister(6, 1);
        for (var voice = 0; voice < 3; voice++) { ay.WriteRegister(voice * 2, 8); ay.WriteRegister(voice * 2 + 1, 0); ay.WriteRegister(8 + voice, 15); }
        var previous = ay.ChannelOutput(channel); var toggles = 0;
        for (var step = 0; step < 4000; step++) { ay.Advance(8); var level = ay.ChannelOutput(channel); if (level != previous) toggles++; previous = level; }
        return toggles;
    }

    private static IEnumerable<DemoCheck> MixerChecks(CancellationToken cancellationToken)
    {
        for (var channel = 0; channel < 3; channel++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = (char)('A' + channel);
            var toneOnly = OutputToggles(channel, 0x3F & ~(1 << channel) & ~0x38 | 0x38);   // ton tylko na tym kanale
            var noiseOnly = OutputToggles(channel, 0x3F & ~(1 << (channel + 3)) | 0x07);     // szum tylko na tym kanale
            var silent = OutputToggles(channel, 0x3F);                                        // ton i szum wyłączone
            var neighbour = OutputToggles((channel + 1) % 3, 0x3F & ~(1 << channel) & ~0x38 | 0x38); // sąsiedni kanał nie dostaje niczego
            yield return DemoCheck.True($"Mikser R7 kanał {name}: ton, szum i cisza", toneOnly > 20 && noiseOnly > 20 && silent == 0 && neighbour == 0, "ton i szum przełączają wyjście, cisza = 0 zmian, sąsiad = 0 zmian", $"ton {toneOnly}, szum {noiseOnly}, cisza {silent}, sąsiad {neighbour}");
        }
    }

    private static int VolumeLevel(int level) { var ay=new Ay38910(); ay.WriteRegister(7,0x3F); ay.WriteRegister(8,(byte)level); return Math.Abs(ay.ChannelOutput(0)); }
}

/// <summary>Pokazuje osiem podstawowych przebiegów obwiedni AY/YM.</summary>
public sealed class AyEnvelopesDemo : ChipDemo
{
    private static readonly DemoChoice[] ShapeChoices = new[] { @"\___", @"\___", @"\___", @"\___", @"/___", @"/___", @"/___", @"/___", @"\\\\", @"\___", @"\/\/", @"\¯¯¯", @"////", @"/¯¯¯", @"/\/\", @"/___" }
        .Select(static (label, index) => new DemoChoice(index, $"{index:X1} {label}")).ToArray();
    private Ay38910 _ay=new();
    public override string Id=>"ay8910.envelopes";
    public override string Chip=>"AY-3-8910 / YM2149";
    public override string Group=>"MSX / Amstrad CPC";
    public override string Title=>"AY / YM — 16 kształtów obwiedni";
    public override string Description=>"Pokazuje rampy, podtrzymanie i cykliczne kształty obwiedni PSG.";
    public override long ClockHz=>Ay38910.DefaultClockHz;
    public override DemoCapabilities Capabilities=>DemoCapabilities.Waveform|DemoCapabilities.Registers|DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters=>[new("shape","Kształt",DemoParameterKind.Choice,10,0,15,Choices:ShapeChoices),new("period","Okres EP",DemoParameterKind.Number,100,1,65535),new("variant","Wariant",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"AY-3-8910"),new(1,"YM2149")])];
    protected override void OnReset()=>Configure();
    protected override void OnStep(long cycles){_ay.Advance(cycles);Trace("obwiednia",TraceKind.Analog,ClockHz,_ay.EnvelopeStep/(float)(_ay.Name=="YM2149"?31:15));}
    protected override void OnParameterChanged(string key,double value)=>Configure();
    protected override IReadOnlyList<RegisterView> ReadRegisters()=>Enumerable.Range(0,16).Select(index=>new RegisterView($"R{index:X2}",index,_ay.ReadRegister(index))).ToArray();
    protected override string? ReadText()=>$"Kształt R13=${(int)Values["shape"]:X1}, poziom {_ay.EnvelopeStep}";
    public override IReadOnlyList<ChipScenario> Scenarios=>
    [
        new("decay","Opadająca (kształty 0–3, 9, 11)","Poziom schodzi od maksimum do zera; kształty 9 i 11 potem trzymają poziom.",new Dictionary<string,double>{["shape"]=0},["variant","period"]),
        new("attack","Narastająca (kształty 4–7, 13, 15)","Poziom rośnie od zera do maksimum; kształty 13 i 15 potem trzymają poziom.",new Dictionary<string,double>{["shape"]=4},["variant","period"]),
        new("sawDown","Piła w dół (kształt 8) i okres","Kształt 8 powtarza opadanie; sprawdza okres obwiedni i liczbę poziomów.",new Dictionary<string,double>{["shape"]=8},["variant","period"]),
        new("triangle","Trójkąt (kształty 10, 14)","Kształty 10 i 14 zmieniają kierunek po każdym przebiegu.",new Dictionary<string,double>{["shape"]=10},["variant","period"]),
        new("sawUp","Piła w górę (kształt 12)","Kształt 12 powtarza narastanie od zera.",new Dictionary<string,double>{["shape"]=12},["variant","period"]),
        new("restart","Zapis R13 restartuje obwiednię","Ponowny zapis R13 zaczyna kształt od początku.",new Dictionary<string,double>{["shape"]=12},["variant","period"]),
    ];
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)=>RunAllScenarioChecks(values,cancellationToken);
    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId,IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)=>scenarioId switch
    {
        "decay"=>ShapeChecks([0,1,2,3,9,11],cancellationToken),
        "attack"=>ShapeChecks([4,5,6,7,13,15],cancellationToken),
        "sawDown"=>ShapeChecks([8],cancellationToken).Concat(PeriodChecks(cancellationToken)).Concat(EnvelopePeriodChecks(cancellationToken)),
        "triangle"=>ShapeChecks([10,14],cancellationToken),
        "sawUp"=>ShapeChecks([12],cancellationToken),
        "restart"=>RestartChecks(cancellationToken),
        _=>throw new KeyNotFoundException(scenarioId),
    };
    private static IEnumerable<DemoCheck> ShapeChecks(int[] shapes,CancellationToken cancellationToken)
    {
        foreach(var variant in Enum.GetValues<AyVariant>())
        {
            var maximum=variant==AyVariant.Ym2149?31:15; var stepCycles=variant==AyVariant.Ym2149?8:16; var segment=maximum+1;
            foreach(var shape in shapes)
            {
                cancellationToken.ThrowIfCancellationRequested(); var ay=CreateEnvelope(variant,shape,1); var previous=0;
                foreach(var progress in new[]{0,segment/4,segment/2,3*segment/4,segment+segment/4,segment+segment/2})
                {
                    if(progress>previous)ay.Advance((long)(progress-previous)*stepCycles);
                    var expected=AyDemoHelpers.ExpectedEnvelopeLevel(shape,progress,maximum);
                    yield return DemoCheck.Equal($"{variant} kształt {shape:X1} krok {progress}",expected,ay.EnvelopeStep);
                    previous=progress;
                }
            }
        }
    }

    private static IEnumerable<DemoCheck> PeriodChecks(CancellationToken cancellationToken)
    {
        foreach(var variant in Enum.GetValues<AyVariant>())
        {
            var maximum=variant==AyVariant.Ym2149?31:15; var stepCycles=variant==AyVariant.Ym2149?8:16;
            var period=CreateEnvelope(variant,8,1); period.Advance(256);
            yield return DemoCheck.Equal($"{variant} okres obwiedni",maximum,period.EnvelopeStep);
            var levels=Enumerable.Range(0,maximum+1).Select(progress=>{var ay=CreateEnvelope(variant,8,1);ay.Advance((long)progress*stepCycles);return ay.EnvelopeStep;}).Distinct().Count();
            yield return DemoCheck.Equal($"{variant} poziomy obwiedni",maximum+1,levels);
        }
    }

    private static IEnumerable<DemoCheck> EnvelopePeriodChecks(CancellationToken cancellationToken)
    {
        // Krok obwiedni trwa EP × (16 taktów AY lub 8 YM): przy EP = 3 poziom rośnie dopiero po 3 krokach.
        foreach(var variant in Enum.GetValues<AyVariant>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stepCycles=variant==AyVariant.Ym2149?8:16;
            var ay=CreateEnvelope(variant,12,3); var before=ay.EnvelopeStep; ay.Advance(stepCycles*3L*2); var afterTwoSteps=ay.EnvelopeStep;
            var one=CreateEnvelope(variant,12,1); one.Advance(stepCycles*2L);
            yield return DemoCheck.True($"{variant} EP=3: krok trwa 3× dłużej niż przy EP=1",before==0&&afterTwoSteps==2&&one.EnvelopeStep==2,"2 kroki po 6 okresach EP=3 i po 2 okresach EP=1",$"EP=3: {before}→{afterTwoSteps}, EP=1: {one.EnvelopeStep}");
        }
    }

    private static IEnumerable<DemoCheck> RestartChecks(CancellationToken cancellationToken)
    {
        foreach(var variant in Enum.GetValues<AyVariant>())
        {
            var maximum=variant==AyVariant.Ym2149?31:15; var stepCycles=variant==AyVariant.Ym2149?8:16;
            var restart=CreateEnvelope(variant,12,1);restart.Advance((long)stepCycles*4);restart.WriteRegister(13,12);
            yield return DemoCheck.Equal($"{variant} zapis R13 restartuje",AyDemoHelpers.ExpectedEnvelopeLevel(12,0,maximum),restart.EnvelopeStep);
        }
    }
    private void Configure(){_ay=new(variant:(AyVariant)(int)Values["variant"]);_ay.WriteRegister(11,(byte)((int)Values["period"]&0xFF));_ay.WriteRegister(12,(byte)((int)Values["period"]>>8));_ay.WriteRegister(13,(byte)Values["shape"]);_ay.WriteRegister(8,0x10);}
    private static Ay38910 CreateEnvelope(AyVariant variant,int shape,int period){var ay=new Ay38910(variant:variant);ay.WriteRegister(11,(byte)period);ay.WriteRegister(12,0);ay.WriteRegister(13,(byte)shape);return ay;}
}

/// <summary>Odtwarza motyw „Ody do radości” i rozpoznaje częstotliwości kolejnych nut.</summary>
public sealed class AyTuneDemo : ChipDemo
{
    private static readonly (string Name,double Hz)[] Song=[("E4",329.63),("E4",329.63),("F4",349.23),("G4",392),("G4",392),("F4",349.23),("E4",329.63),("D4",293.66),("C4",261.63),("C4",261.63),("D4",293.66),("E4",329.63),("E4",329.63),("D4",293.66),("D4",293.66),("D4",293.66),("E4",329.63),("E4",329.63),("F4",349.23),("G4",392),("G4",392),("F4",349.23),("E4",329.63),("D4",293.66),("C4",261.63),("C4",261.63),("D4",293.66),("E4",329.63),("D4",293.66),("C4",261.63),("C4",261.63),("C4",261.63)];
    private static readonly double[] Candidates=Enumerable.Range(0,12).Select(semitone=>261.625565*Math.Pow(2,semitone/12d)).ToArray();
    private Ay38910 _ay=new(); private PcmRing _pcm=new(); private int _note; private long _remaining;
    public override string Id=>"ay8910.tune"; public override string Chip=>"AY-3-8910 / YM2149"; public override string Group=>"MSX / Amstrad CPC"; public override string Title=>"AY — Oda do radości"; public override string Description=>"Odtwarza melodię na kanale A, opcjonalny bas na B i perkusyjny szum na C."; public override long ClockHz=>Ay38910.DefaultClockHz;
    public override DemoCapabilities Capabilities=>DemoCapabilities.Audio|DemoCapabilities.Waveform|DemoCapabilities.Registers|DemoCapabilities.Events|DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters=>[new("variant","Wariant",DemoParameterKind.Choice,0,0,1,Choices:[new(0,"AY-3-8910"),new(1,"YM2149")]),new("tempo","Tempo",DemoParameterKind.Number,120,60,240),new("bass","Bas",DemoParameterKind.Toggle,1,0,1)];
    protected override void OnReset(){_ay=new(variant:(AyVariant)(int)Values["variant"]);Audio=new PcmRing();_pcm=new PcmRing();_ay.AttachOutput(_pcm);_note=0;ConfigureNote();}
    protected override void OnParameterChanged(string key,double value){_ay=new(variant:(AyVariant)(int)Values["variant"]);_pcm=new PcmRing();_ay.AttachOutput(_pcm);_note=0;ConfigureNote();}
    protected override void OnStep(long cycles){var remaining=cycles;while(remaining>0){var step=Math.Min(remaining,_remaining);_ay.Advance(step);remaining-=step;_remaining-=step;if(_remaining==0){_note=(_note+1)%Song.Length;ConfigureNote();}}var buffer=new short[2048];while(true){var count=_pcm.Read(buffer);if(count==0)break;for(var i=0;i<count;i++)EmitSample(buffer[i]);}Trace("kanał-A",TraceKind.Analog,ClockHz,_ay.ChannelOutput(0)/32767f);}
    protected override IReadOnlyList<RegisterView> ReadRegisters()=>Enumerable.Range(0,16).Select(index=>new RegisterView($"R{index:X2}",index,_ay.ReadRegister(index))).ToArray();
    protected override string? ReadText()=>Song[_note].Name;
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)
    {
        const int tempo=120;var beatCycles=Ay38910.DefaultClockHz*60/tempo;var totalCycles=0L;var sampleRing=new PcmRing();var ay=new Ay38910();ay.AttachOutput(sampleRing);var measured=0;var passed=0;
        for(var index=0;index<Song.Length;index++)
        {
            cancellationToken.ThrowIfCancellationRequested();var note=Song[index];var period=(int)Math.Round(Ay38910.DefaultClockHz/(16*note.Hz));ay.WriteRegister(0,(byte)period);ay.WriteRegister(1,(byte)(period>>8));ay.WriteRegister(7,0x3E);ay.WriteRegister(8,15);
            ay.Advance(beatCycles/5);sampleRing.Clear();ay.Advance(beatCycles*3/5);var samples=new short[Math.Min(sampleRing.Count,16_384)];var count=sampleRing.Read(samples);var frequency=AudioAnalysis.DominantFrequency(samples.AsSpan(0,count),44_100,Candidates);var ok=Math.Abs(frequency-note.Hz)<=note.Hz*.01;passed+=ok?1:0;measured++;totalCycles+=beatCycles;ay.Advance(beatCycles-beatCycles/5-beatCycles*3/5);
        }
        yield return DemoCheck.Equal("Nuty poprawnie rozpoznane",Song.Length,passed);
        yield return DemoCheck.Equal("Zdarzenia nut",Song.Length,measured);
        yield return DemoCheck.WithinPercent("Czas całej melodii",Song.Length*60d/tempo,totalCycles/(double)Ay38910.DefaultClockHz,1,"s");
    }
    // Mikser 0x1C: ton A (melodia), ton B (bas dwie oktawy niżej), szum tylko na C. C gra z obwiedni 9 (opadanie ~58 ms), restartowanej zapisem R13 co nutę.
    private void ConfigureNote(){var note=Song[_note];var period=(int)Math.Round(Ay38910.DefaultClockHz/(16*note.Hz));var bass=period*4;_ay.WriteRegister(0,(byte)period);_ay.WriteRegister(1,(byte)(period>>8));_ay.WriteRegister(2,(byte)bass);_ay.WriteRegister(3,(byte)(bass>>8));_ay.WriteRegister(7,0x1C);_ay.WriteRegister(8,15);_ay.WriteRegister(9,(byte)(Values["bass"]>0?9:0));_ay.WriteRegister(10,0x10);_ay.WriteRegister(6,4);_ay.WriteRegister(11,400&0xFF);_ay.WriteRegister(12,400>>8);_ay.WriteRegister(13,9);_remaining=(long)(ClockHz*60/Values["tempo"]);Record("Nuta",note.Name);}
}
