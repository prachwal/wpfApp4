using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Chips.C64.Cia;
using System.Globalization;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Demonstracje timerów, zegara TOD, portu szeregowego i joysticka CIA 6526.</summary>
public sealed class Cia6526TimersDemo : ChipDemo
{
    private Cia6526 _cia = new();
    private bool _lastIrq;
    public override string Id => "cia6526.timers";
    public override string Chip => "CIA 6526";
    public override string Group => "Commodore";
    public override string Title => "CIA 6526 — timery A/B";
    public override string Description => "Pokazuje timer A CIA: przerwanie underflow i impuls na wyjściu PB6 (tryb PBON).";
    public override long ClockHz => Cia6526.PalClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters => [new("latch", "Zatrzask timera A", DemoParameterKind.Number, 985, 1, 65535)];
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("continuous", "Timer A — ciągły", "Timer A przeładowuje się z zatrzasku po każdym underflow i zgłasza IRQ; force-load ładuje zatrzask do licznika.",
            null, ["latch"]),
        new("oneShot", "Timer A i B — jednorazowo", "Timer A w trybie one-shot zatrzymuje się po pierwszym underflow; timer B w tym samym trybie robi jeden underflow i stop.",
            null, ["latch"]),
        new("pb6", "Timer A — impuls na PB6", "Underflow timera A daje impuls na PB6 (tryb PBON); tryb toggle przełącza PB6 przy każdym underflow.",
            null, ["latch"]),
        new("pb7", "Timer B — impuls na PB7", "Underflow timera B daje impuls na PB7 (CRB b1 = PBON, b2 = 0), a w trybie toggle przełącza PB7; PB6 zostaje nietknięty.",
            null, []),
        new("cascade", "Timer B — liczy underflow A", "Timer B zlicza underflow timera A (CRB b6–b5 = 10).",
            null, []),
        new("cnt", "Timer B — zbocza CNT", "Timer B liczy narastające zbocza na CNT (CRB = 21h). Sprawdzenia obejmują też tryb z bramką CNT (CRB = 61h).",
            null, []),
        new("icr", "ICR — maska i kasowanie", "Flagi ICR są ustawiane zawsze; linia IRQ zależy od maski, a odczyt ICR je kasuje.",
            null, ["latch"]),
    ];
    protected override void OnReset() { _cia = new(); Configure(); }
    protected override void OnStep(long cycles) { _cia.Advance(cycles); var irq = _cia.IrqAsserted; Trace("IRQ", TraceKind.Digital, ClockHz, irq ? 1 : 0); Trace("PB6", TraceKind.Digital, ClockHz, (_cia.Peek(1) & 0x40) != 0 ? 1 : 0); if (irq && !_lastIrq) Record("IRQ", "underflow timera A"); _lastIrq = irq; }
    protected override void OnParameterChanged(string key, double value) { Configure(); }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("TA",4,_cia.Peek(4)),new("CRA",14,_cia.Peek(14)),new("ICR",13,_cia.Peek(13))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("IRQ",_cia.IrqAsserted,LedColor.Red),new("PB6",(_cia.Peek(1)&0x40)!=0,LedColor.Green)];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string,double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "continuous" => ContinuousChecks(cancellationToken),
        "oneShot" => OneShotChecks(cancellationToken),
        "pb6" => PbChecks(cancellationToken),
        "pb7" => Pb7Checks(cancellationToken),
        "cascade" => CascadeChecks(cancellationToken),
        "cnt" => CntChecks(cancellationToken),
        "icr" => IcrChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> ContinuousChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(4,3); cia.Write(5,0); cia.Write(13,0x81); cia.Write(14,1);
        var tenUnderflows=true; cia.Advance(2); for(var period=0;period<10;period++){cia.Advance(4);tenUnderflows&=(cia.Read(13)&1)!=0;}
        yield return DemoCheck.True("Timer A: 10 okresów latch+1",tenUnderflows,"10 przerwań co 4 takty po 2 taktach opóźnienia startu",$"counter={cia.TimerACounter}");
        cia = new Cia6526(); cia.Write(4,5); cia.Write(5,0); cia.Write(4,9); cia.Write(14,0x10); cia.Advance(2); yield return DemoCheck.Equal("Force-load ładuje latch po 2 taktach",(byte)9,cia.Read(4));
    }

    private static IEnumerable<DemoCheck> OneShotChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(4,3); cia.Write(5,0); cia.Write(14,9); cia.Advance(6); yield return DemoCheck.Equal("One-shot zatrzymuje timer A",(byte)0,(byte)(cia.Read(14)&1));
        cia = new Cia6526(); cia.Write(6,2); cia.Write(7,0); cia.Write(15,0x09); cia.Advance(5); var oneShotFlag=cia.Peek(13)&2; var oneShotStopped=(cia.Read(15)&1)==0; cia.Read(13); cia.Advance(10); var oneShotAgain=cia.Peek(13)&2;
        yield return DemoCheck.True("Timer B one-shot: jeden underflow, potem stop", oneShotFlag!=0&&oneShotStopped&&oneShotAgain==0, "ICR bit 1 po 5 taktach (2 opóźnienia startu + zatrzask 2 + 1), CRB b0=0, brak kolejnej flagi", $"flaga={oneShotFlag}, stop={oneShotStopped}, ponownie={oneShotAgain}");
    }

    private static IEnumerable<DemoCheck> PbChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(3,0x40); cia.Write(4,1); cia.Write(5,0); cia.Write(14,0x03); cia.Advance(3); var pulseHigh=(cia.Read(1)&0x40)!=0; cia.Advance(1); var pulseLow=(cia.Read(1)&0x40)==0;
        yield return DemoCheck.True("PB6 generuje impuls na underflow",pulseHigh&&pulseLow,"impuls PB6 na wyjściu","wysoki po underflow, niski po takcie");
        cia = new Cia6526(); cia.Write(3,0x40); cia.Write(4,0); cia.Write(5,0); cia.Write(14,0x07); cia.Advance(2); var toggleLow=(cia.Read(1)&0x40)==0; cia.Advance(1); var toggleHigh=(cia.Read(1)&0x40)!=0;
        yield return DemoCheck.True("PB6 przełącza stan w trybie toggle",toggleLow&&toggleHigh,"zmiana przy każdym underflow",$"{toggleLow}/{toggleHigh}");
    }

    private static IEnumerable<DemoCheck> Pb7Checks(CancellationToken cancellationToken)
    {
        // Timer B, CRB b1 = PBON kieruje wyjście timera na PB7, b2 wybiera impuls (0) lub przełączanie (1) (datasheet 6526, rozdz. CRB).
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(3,0x80); cia.Write(6,1); cia.Write(7,0); cia.Write(15,0x03); cia.Advance(3); var pulseHigh=(cia.Read(1)&0x80)!=0; cia.Advance(1); var pulseLow=(cia.Read(1)&0x80)==0;
        yield return DemoCheck.True("PB7 generuje impuls na underflow timera B",pulseHigh&&pulseLow,"wysoki po underflow, niski po takcie",$"{pulseHigh}/{pulseLow}");
        cia = new Cia6526(); cia.Write(3,0x80); cia.Write(6,0); cia.Write(7,0); cia.Write(15,0x07); cia.Advance(2); var toggleLow=(cia.Read(1)&0x80)==0; cia.Advance(1); var toggleHigh=(cia.Read(1)&0x80)!=0;
        yield return DemoCheck.True("PB7 przełącza stan w trybie toggle",toggleLow&&toggleHigh,"zmiana przy każdym underflow",$"{toggleLow}/{toggleHigh}");
        cia = new Cia6526(); cia.Write(3,0xC0); cia.Write(6,1); cia.Write(7,0); cia.Write(15,0x03); cia.Advance(4);
        yield return DemoCheck.True("Timer B nie rusza PB6",(cia.Read(1)&0x40)==0,"PB6 = 0 (CRA b1 = 0)",$"PB={cia.Read(1):X2}");
    }

    private static IEnumerable<DemoCheck> CascadeChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(6,0); cia.Write(7,0); cia.Write(15,0x41); cia.Write(4,0); cia.Write(5,0); cia.Write(14,1); cia.Advance(4); yield return DemoCheck.True("Timer B zlicza underflow A",(cia.Read(13)&2)!=0,"ICR bit 1",$"ICR={cia.Read(13):X2}");
    }

    private static IEnumerable<DemoCheck> CntChecks(CancellationToken cancellationToken)
    {
        // Timer B, CRB b6-5: 01 = zbocza narastające CNT, 10 = underflow timera A, 11 = underflow A tylko przy CNT wysokim.
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.SetCntPin(false); cia.Write(6,2); cia.Write(7,0); cia.Write(15,0x21);
        cia.SetCntPin(true); cia.SetCntPin(false); cia.SetCntPin(true); cia.SetCntPin(false); var cntAfterTwo=cia.Peek(13)&2; cia.SetCntPin(true); var cntAfterThree=cia.Peek(13)&2;
        yield return DemoCheck.True("Timer B w trybie CNT: underflow po 3. zboczu", cntAfterTwo==0&&cntAfterThree!=0, "ICR bit 1 dopiero po 3 narastających CNT (latch=2)", $"po 2: {cntAfterTwo}, po 3: {cntAfterThree}");
        cia = new Cia6526(); cia.Write(4,0); cia.Write(5,0); cia.Write(6,1); cia.Write(7,0); cia.Write(15,0x61); cia.Write(14,0x01); cia.SetCntPin(false); cia.Advance(5); var gatedLow=cia.Peek(13)&2; cia.SetCntPin(true); cia.Advance(3); var gatedHigh=cia.Peek(13)&2;
        yield return DemoCheck.True("Timer B tryb 3: liczy underflow A tylko przy CNT wysokim", gatedLow==0&&gatedHigh!=0, "underflowy A przy CNT=0 bez flagi, dwa przy CNT=1 dają flagę", $"CNT=0: {gatedLow}, CNT=1: {gatedHigh}");
    }

    private static IEnumerable<DemoCheck> IcrChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var cia = new Cia6526(); cia.Write(4,1); cia.Write(5,0); cia.Write(13,0x81); cia.Write(14,1); cia.Advance(4); var first=cia.Read(13); yield return DemoCheck.True("Odczyt ICR kasuje flagę i IRQ",(first&0x81)==0x81 && !cia.IrqAsserted,"IRQ wyzerowane po odczycie",$"ICR={first:X2}, IRQ={cia.IrqAsserted}");
        cia = new Cia6526(); cia.Write(4,0); cia.Write(5,0); cia.Write(14,1); cia.Advance(3); var maskedFlags=cia.Read(13); yield return DemoCheck.True("Maska ICR wyłącza linię IRQ",(maskedFlags&1)!=0&&!cia.IrqAsserted,"flaga ustawiona bez IRQ",$"ICR={maskedFlags:X2}, IRQ={cia.IrqAsserted}");
    }

    private void Configure()
    {
        var latch=(ushort)Values["latch"];
        _lastIrq=false;
        _cia.Write(3,0x40); _cia.Write(4,(byte)latch); _cia.Write(5,(byte)(latch>>8));
        _cia.Write(6,2); _cia.Write(7,0);
        _cia.Write(13,0x81);
        // Wariant przebiegu wynika z bieżącego scenariusza: CRA (tryb pracy) i CRB (wejście timera B).
        var (cra, crb) = CurrentScenario?.Id switch
        {
            "oneShot" => ((byte)0x0B, (byte)0x09),
            "cascade" => ((byte)0x03, (byte)0x41),
            "cnt" => ((byte)0x03, (byte)0x21),
            _ => ((byte)0x03, (byte)0x00),
        };
        _cia.Write(14,cra); _cia.Write(15,crb);
    }
}

public sealed class Cia6526TodDemo : ChipDemo
{
    private Cia6526 _cia = new();
    private long _pulseRemainder;
    public override string Id => "cia6526.tod"; public override string Chip => "CIA 6526"; public override string Group => "Commodore"; public override string Title => "CIA 6526 — zegar TOD"; public override string Description => "Sprawdza zegar dziesiętny, alarm i zatrzask TOD układu."; public override long ClockHz => Cia6526.PalClockHz; public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters => [new("todHz","Częstotliwość TOD",DemoParameterKind.Choice,50,50,60,Choices:[new(50,"50 Hz"),new(60,"60 Hz")])];
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("hz50", "TOD — 50 Hz", "Zegar TOD taktowany 50 Hz (CRA b7=1): 50 impulsów przesuwa sekundy, a godziny przenoszą AM/PM.",
            new Dictionary<string, double> { ["todHz"] = 50 }, []),
        new("hz60", "TOD — 60 Hz", "Zegar TOD taktowany 60 Hz (CRA b7=0): 60 impulsów na sekundę; sekundy przesuwają się tak samo jak przy 50 Hz.",
            new Dictionary<string, double> { ["todHz"] = 60 }, []),
        new("latch", "TOD — zatrzask i zapis godzin", "Odczyt TODHR zatrzymuje wskazania do odczytu TOD10; zapis TODHR zatrzymuje zegar, zapis TOD10 go wznawia.",
            null, []),
        new("alarm", "TOD — alarm", "Zgodność czasu z rejestrem alarmu ustawia ICR bit 2 i generuje IRQ.",
            null, []),
    ];
    protected override void OnReset() { _cia=new(); _pulseRemainder=0; _cia.Write(14,(byte)(Values["todHz"]==50?0x80:0)); SetTime(0x00,0x58,0x59,0x91); }
    protected override void OnStep(long cycles) { var numerator=_pulseRemainder+cycles*(long)Values["todHz"]; _cia.AdvanceTodPulses(numerator/ClockHz); _pulseRemainder=numerator%ClockHz; }
    protected override void OnParameterChanged(string key,double value) { if(key=="todHz") { _pulseRemainder=0; _cia.Write(14,(byte)(value==50?0x80:0)); } }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string,double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "hz50" => Hz50Checks(cancellationToken),
        "hz60" => Hz60Checks(cancellationToken),
        "latch" => LatchChecks(cancellationToken),
        "alarm" => AlarmChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> Hz50Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var c=new Cia6526(); c.Write(14,0x80); SetTime(c,0x09,0x59,0x59,0x91); c.AdvanceTodPulses(5); var rollover=(c.Read(11),c.Read(10),c.Read(9),c.Read(8));
        yield return DemoCheck.True("TOD przenosi sekundy i AM/PM",rollover==( (byte)0x12,(byte)0x00,(byte)0x00,(byte)0x00),"12:00:00,0 AM",$"{rollover.Item1:X2}:{rollover.Item2:X2}:{rollover.Item3:X2},{rollover.Item4:X2}");
        c=new Cia6526(); c.Write(14,0x80); SetTime(c,0,0,0,0x11); c.AdvanceTodPulses(50); var palSecond=c.Read(9);
        yield return DemoCheck.True("TOD 50 Hz: 10 dziesiątych na sekundę",palSecond==1,"sekunda po 50 impulsach",$"PAL={palSecond:X2}");
    }

    private static IEnumerable<DemoCheck> Hz60Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var c=new Cia6526(); SetTime(c,0,0,0,0x11); c.AdvanceTodPulses(60); var ntscSecond=c.Read(9);
        yield return DemoCheck.True("TOD 60 Hz: 10 dziesiątych na sekundę",ntscSecond==1,"sekunda po 60 impulsach",$"NTSC={ntscSecond:X2}");
    }

    private static IEnumerable<DemoCheck> LatchChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var c=new Cia6526(); c.Write(14,0x80); SetTime(c,0,0,0,0x11); c.Write(11,0x11); c.AdvanceTodPulses(5); var stopped=c.Read(8); c.Write(8,0); c.AdvanceTodPulses(5); var restarted=c.Read(8);
        yield return DemoCheck.True("Zapis godzin zatrzymuje TOD, zapis dziesiątych wznawia",stopped==0&&restarted==1,"0 przed wznowieniem, 1 po wznowieniu",$"{stopped}/{restarted}");
        c=new Cia6526(); c.Write(14,0x80); SetTime(c,9,0,0,0x11); var latchedHour=c.Read(11); c.AdvanceTodPulses(5); var latchedSecond=c.Read(9); c.Read(8); var freshSecond=c.Read(9);
        yield return DemoCheck.True("Odczyt TODHR zatrzaskuje do TOD10",latchedHour==0x11&&latchedSecond==0&&freshSecond==1,"latched=00, bieżące=01",$"HR={latchedHour:X2}, latched={latchedSecond:X2}, current={freshSecond:X2}");
    }

    private static IEnumerable<DemoCheck> AlarmChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var c=new Cia6526(); c.Write(14,0x80); SetTime(c,0,0,0,0x91); c.Write(15,0x80); c.Write(8,1); c.Write(9,0); c.Write(10,0); c.Write(11,0x91); c.Write(15,0); c.Write(13,0x84); c.AdvanceTodPulses(5); c.Advance(2); var alarmIcr=c.Read(13); yield return DemoCheck.True("Alarm ustawia ICR bit 2",(alarmIcr&0x84)==0x84,"ICR bit 2 i IRQ",$"ICR={alarmIcr:X2}");
        c.Read(13); c.AdvanceTodPulses(5); yield return DemoCheck.True("Alarm zgłasza flagę dokładnie przy zgodności",(c.Read(13)&4)==0,"brak ponownego alarmu do kolejnej zgodności","ICR bit 2 wyzerowany");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("TODHR",11,_cia.Peek(11)),new("TODMIN",10,_cia.Peek(10)),new("TODSEC",9,_cia.Peek(9)),new("TOD10",8,_cia.Peek(8))];
    protected override string? ReadText() { var hour=_cia.Peek(11); return $"{hour&0x1F:X2}:{_cia.Peek(10):X2}:{_cia.Peek(9):X2},{_cia.Peek(8):X2} {((hour&0x80)!=0?"PM":"AM")}"; }
    private void SetTime(byte tenth,byte second,byte minute,byte hour)=>SetTime(_cia,tenth,second,minute,hour);
    private static void SetTime(Cia6526 c,byte tenth,byte second,byte minute,byte hour) { c.Write(8,tenth);c.Write(9,second);c.Write(10,minute);c.Write(11,hour);c.Write(8,tenth); }
}

public sealed class Cia6526SerialDemo : ChipDemo
{
    private Cia6526 _cia=new(); private byte _value=0xA5;
    public override string Id=>"cia6526.serial"; public override string Chip=>"CIA 6526"; public override string Group=>"Commodore"; public override string Title=>"CIA 6526 — rejestr szeregowy"; public override string Description=>"Wysyła i odbiera bajty MSB-first przez SDR, SP i CNT układu."; public override long ClockHz=>Cia6526.PalClockHz; public override DemoCapabilities Capabilities=>DemoCapabilities.Registers|DemoCapabilities.Events|DemoCapabilities.Waveform;
    public override IReadOnlyList<DemoParameter> Parameters=>[new("value","Bajt",DemoParameterKind.Number,165,0,255),new("direction","Kierunek",DemoParameterKind.Choice,1,0,1,Choices:[new(0,"wejście"),new(1,"wyjście")]),new("taLatch","Zatrzask TA",DemoParameterKind.Number,1,1,255)];
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("out", "SDR — wyjście", "Bajt z SDR wychodzi MSB-first na SP, takt na CNT (CRA b6=1, tryb wyjścia).",
            new Dictionary<string, double> { ["direction"] = 1 }, ["value", "taLatch"]),
        new("in", "SDR — wejście", "SDR zbiera bity z SP na zboczach CNT (CRA b6=0, tryb wejścia); po ośmiu taktach flaga ICR bit 3.",
            new Dictionary<string, double> { ["direction"] = 0 }, ["taLatch"]),
        new("link", "Łącze dwóch CIA", "Dwa układy CIA wymieniają 16 bajtów przez SP i CNT. Druga strona łącza jest skryptem odpowiadającym pętli CPU.",
            new Dictionary<string, double> { ["direction"] = 1 }, ["value", "taLatch"]),
    ];
    protected override void OnReset(){_value=(byte)Values["value"]; Configure();}
    protected override void OnStep(long cycles){_cia.Advance(cycles);}
    protected override void OnParameterChanged(string key,double value){_value=(byte)Values["value"];Configure();}
    protected override IReadOnlyList<RegisterView> ReadRegisters()=>[new("SDR",12,_cia.Peek(12)),new("CRA",14,_cia.Peek(14)),new("ICR",13,_cia.Peek(13))];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string,double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "out" => OutChecks(cancellationToken),
        "in" => InChecks(cancellationToken),
        "link" => LinkChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> OutChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var c=new Cia6526(); c.Write(4,0);c.Write(5,0);c.Write(14,0x41); c.Advance(2); var bits=new List<int>(); c.CntOutputChanged += high => { if(high) bits.Add(c.SerialOutputLevel?1:0); }; c.Write(12,0xA5);
        c.Advance(16); var expected=new[]{1,0,1,0,0,1,0,1};
        yield return DemoCheck.True("Wyjście SDR MSB-first",bits.SequenceEqual(expected),"10100101 MSB-first",string.Concat(bits.Select(x=>x.ToString(CultureInfo.InvariantCulture))));
    }

    private static IEnumerable<DemoCheck> InChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); var expected=new[]{1,0,1,0,0,1,0,1};
        var c=new Cia6526(); c.SetCntPin(false); c.Write(13,0x88); c.Write(12,0); foreach(var bit in expected){c.SetSerialPin(bit!=0);c.SetCntPin(true);c.SetCntPin(false);} c.Advance(2); var icr=c.Read(13); yield return DemoCheck.True("Wejście SDR przez CNT/SP",c.Read(12)==0xA5 && (icr&0x88)==0x88,"SDR=A5, IRQ bit 3",$"SDR={c.Read(12):X2}, ICR={icr:X2}");
    }

    private static IEnumerable<DemoCheck> LinkChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sender=new Cia6526(); var receiver=new Cia6526(); receiver.SetCntPin(false); receiver.SetSerialPin(false); receiver.Write(13,0x88); sender.SerialOutputChanged+=receiver.SetSerialPin; sender.CntOutputChanged+=receiver.SetCntPin; sender.Write(4,0);sender.Write(5,0);sender.Write(14,0x41); sender.Advance(2);
        var payload=Enumerable.Range(0,16).Select(static value=>(byte)(value*17)).ToArray();var received=new List<byte>();
        foreach(var value in payload){sender.Write(12,value);sender.Advance(16);received.Add(receiver.Read(12));sender.Read(13);receiver.Read(13);}
        yield return DemoCheck.True("Łącze dwóch CIA: 16 bajtów",received.SequenceEqual(payload),"16 bajtów bez błędów",$"Odebrano {received.Count(value=>payload.Contains(value))}/16");
    }

    private void Configure(){_cia=new();_cia.SerialOutputChanged+=high=>{Trace("SP",TraceKind.Digital,ClockHz,high?1:0);Record("SP",high?"1":"0");};_cia.CntOutputChanged+=high=>{Trace("CNT",TraceKind.Digital,ClockHz,high?1:0);Record("CNT",high?"↑":"↓");};var output=Values["direction"]!=0;var latch=(ushort)Values["taLatch"];_cia.Write(4,(byte)latch);_cia.Write(5,(byte)(latch>>8));_cia.Write(14,(byte)(1|(output?0x40:0)));_cia.Write(12,_value);}
}

public sealed class Cia6526JoystickDemo : ChipDemo
{
    private Cia6526 _cia=new();
    public override string Id=>"cia6526.joystick";public override string Chip=>"CIA 6526";public override string Group=>"Commodore";public override string Title=>"CIA1 — joystick";public override string Description=>"Mapuje pięć przycisków pada na bity portu A układu CIA.";public override long ClockHz=>Cia6526.PalClockHz;public override DemoCapabilities Capabilities=>DemoCapabilities.Registers|DemoCapabilities.Leds|DemoCapabilities.Pad;
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("pad", "Port A — pad (joystick 2)", "Port A z pada: pięć przycisków w PA[4:0] (aktywne niskim), PA[7:5] pozostają wysokie.", null, null),
        new("directions", "Port B — joystick 1", "Port B z DDRB=0 czyta przyciski joysticka 1 w PB[4:0]; pad steruje też portem B. DDRB wybiera wejścia z pinów lub wyjścia z PRB.", null, null),
        new("matrix", "Macierz klawiatury", "PRA wybiera kolumnę (wyjście), PRB czyta wiersze (wejście); klawisz w kolumnie 5, wierszu 2 daje jedno trafienie.", null, null),
    ];
    protected override void OnReset()=>_cia=new(); protected override void OnStep(long cycles){}

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string,double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "pad" => PadChecks(cancellationToken),
        "directions" => DirectionChecks(cancellationToken),
        "matrix" => MatrixChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> PadChecks(CancellationToken cancellationToken)
    {
        var cia=new Cia6526();var low=true;var high=true;var single=true;
        for(var i=0;i<32;i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            cia.PortAInput=(byte)(0xE0|(~i&0x1F));
            var value=cia.Peek(0);
            low&=(value&0x1F)==(~i&0x1F);
            high&=(value&0xE0)==0xE0;
        }
        for(var bit=0;bit<5;bit++)
        {
            cia.PortAInput=(byte)(0xFF&~(1<<bit));
            single&=(~cia.Peek(0)&0x1F)==(1<<bit);
        }
        yield return DemoCheck.True("Wszystkie 32 kombinacje pada",low,"PRA[4:0] = ~przyciski",$"PRA={cia.Peek(0):X2}");
        yield return DemoCheck.True("Bity 5–7 portu A pozostają wysokie",high,"PRA[7:5] = 111","bez zmian dla 32 kombinacji");
        yield return DemoCheck.True("Każdy przycisk zeruje własny bit",single,"jeden przycisk = jeden bit","5/5 przycisków");
    }

    private static IEnumerable<DemoCheck> DirectionChecks(CancellationToken cancellationToken)
    {
        // Port B (joystick 1): DDRB=0 to wejścia z pinów, DDRB=1 to wyjścia z PRB.
        var portB = new Cia6526(); var lowB = true;
        for (var i = 0; i < 32; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            portB.PortBInput = (byte)(0xE0 | (~i & 0x1F));
            lowB &= (portB.Peek(1) & 0x1F) == (~i & 0x1F);
        }
        yield return DemoCheck.True("Port B jako joystick 1 (DDRB=0): PB[4:0] = ~przyciski", lowB, "32 kombinacje, PRB[4:0] = ~przyciski", $"DDRB={portB.Peek(3):X2}");

        var mixedB = new Cia6526(); mixedB.Write(3, 0x0F); mixedB.Write(1, 0x05); mixedB.PortBInput = 0xFF;
        yield return DemoCheck.Equal("DDRB: wyjścia z PRB, wejścia z pinów", (byte)0xF5, mixedB.Peek(1));
    }

    private static IEnumerable<DemoCheck> MatrixChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Macierz klawiatury: PRA wybiera kolumnę (wyjście), PRB czyta wiersze (wejście). Klawisz w kolumnie 5, wierszu 2.
        var matrix = new Cia6526(); matrix.Write(2, 0xFF); matrix.Write(3, 0x00);
        var found = new List<string>();
        for (var column = 0; column < 8; column++)
        {
            matrix.Write(0, (byte)~(1 << column));
            matrix.PortBInput = (byte)~(column == 5 ? 1 << 2 : 0);
            var rows = (~matrix.Peek(1)) & 0xFF;
            for (var row = 0; row < 8; row++) if ((rows & (1 << row)) != 0) found.Add($"{column}:{row}");
        }
        yield return DemoCheck.Equal("Skan macierzy: klawisz w kolumnie 5, wierszu 2", "5:2", string.Join(",", found));
    }

    protected override void OnPad(DemoPad pad)
    {
        var value = (byte)(0xE0 | (~(byte)pad.Buttons & 0x1F));
        _cia.PortAInput = value;
        if (CurrentScenario?.Id == "directions") _cia.PortBInput = value;
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters()=>[new("PRA",0,_cia.Peek(0)),new("DDRA",2,_cia.Peek(2)),new("PRB",1,_cia.Peek(1))];
    protected override IReadOnlyList<DemoLed> ReadLeds()=>[new("GÓRA",(_cia.Peek(0)&1)==0,LedColor.Green),new("DÓŁ",(_cia.Peek(0)&2)==0,LedColor.Green),new("LEWO",(_cia.Peek(0)&4)==0,LedColor.Green),new("PRAWO",(_cia.Peek(0)&8)==0,LedColor.Green),new("OGIEŃ",(_cia.Peek(0)&16)==0,LedColor.Red)];
}
