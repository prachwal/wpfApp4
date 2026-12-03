using System.Globalization;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// PIT 8253 kanał 0 → PIC 8259 IRQ0 → prawdziwy 8088 (<see cref="Pc8088Rig"/>). Program inicjalizuje PIC i PIT jak BIOS,
/// procedury obsługi (ISR) liczą przerwania w RAM, wysyłają EOI i kończą się IRET — wszystko wykonuje CPU, demo tylko zgłasza IRQ1 i patrzy.
/// </summary>
public sealed class Pic8259IrqChainDemo : ChipDemo
{
    private const long CpuHz = 4_772_727;
    private const double PitHz = CpuHz / (double)Pit8253.InputClockDivider;
    private Pc8088Rig _rig = new();

    public override string Id => "pic8259.irq-chain";
    public override string Chip => "PIC 8259 + PIT 8253 + 8088";
    public override string Group => "IBM PC";
    public override string Title => "PIC 8259 — priorytety i EOI";
    public override string Description => "PIT IRQ0 i klawiatura IRQ1 przez PIC 8259 do prawdziwego 8088: CPU inicjalizuje PIC jak BIOS (ICW1 13h, ICW2 08h, ICW4 09h), a procedury INT 8/INT 9 liczą przerwania, wysyłają EOI i wracają IRET.";
    public override long ClockHz => CpuHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds | DemoCapabilities.Waveform;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("pitDivisor", "Dzielnik PIT", DemoParameterKind.Number, 65536, 100, 65536),
        new("irq1", "Zgłoś IRQ1", DemoParameterKind.Action, 0),
        new("mask", "Maska IMR", DemoParameterKind.Number, 0, 0, 255),
        new("handlerCycles", "Czas procedury IRQ0", DemoParameterKind.Number, 0, 0, 100000, 1, "takty"),
        new("handler1Cycles", "Czas procedury IRQ1", DemoParameterKind.Number, 0, 0, 200000, 1, "takty"),
        new("nested", "STI w procedurze IRQ1", DemoParameterKind.Toggle, 0),
        new("autoEoi", "Auto-EOI", DemoParameterKind.Toggle, 0),
        new("specificEoi", "Specyficzne EOI", DemoParameterKind.Toggle, 0),
        new("ocw3", "Procedura IRQ0 czyta IRR/ISR (OCW3)", DemoParameterKind.Toggle, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("timer", "IRQ0 18,2 Hz (INT 8 z EOI)", "PIT dzieli 1,19 MHz przez 65536; każdy tik to INTA → wektor 08, procedura 8088 zwiększa licznik w RAM, wysyła EOI 20h i robi IRET.",
            P(65536), ["pitDivisor", "irq1"]),
        new("pending", "IRQ1 czeka na EOI IRQ0", "Procedura IRQ0 kończy się EOI dopiero po N taktach; IRQ1 zgłoszone w tym czasie czeka w IRR i dostaje INTA → 09 po EOI i IRET.",
            P(65536, handler0: 100000), ["handlerCycles", "irq1"]),
        new("nested", "Zagnieżdżenie (STI w ISR IRQ1)", "Procedura IRQ1 włącza przerwania (STI) i długo pracuje; IRQ0 o wyższym priorytecie przerywa ją — ISR=03, EOI procedury IRQ0 kasuje tylko bit 0.",
            P(11932, handler1: 100000, nested: true), ["handler1Cycles", "irq1"]),
        new("mask", "Maska IMR", "CPU wpisuje IMR=01: IRQ0 zostaje w IRR bez INTA, IRQ1 przechodzi. Po zdjęciu maski IRQ0 jest obsłużone przed IRQ1.",
            P(11932, mask: 1), ["mask", "irq1"]),
        new("aeoi", "Auto-EOI", "ICW4=0Bh: PIC kasuje ISR już w cyklu INTA, procedura nie wysyła EOI.",
            P(11932, autoEoi: true), ["pitDivisor", "irq1"]),
        new("seoi", "Specyficzne EOI", "Procedury wysyłają EOI 60h (IRQ0) i 61h (IRQ1); w zagnieżdżeniu każda kasuje dokładnie swój bit ISR.",
            P(11932, handler1: 100000, nested: true, specificEoi: true), ["irq1"]),
        new("slow", "Długa procedura — zgubione przerwania", "Procedura IRQ0 trwa dłużej niż okres PIT; kolejne zbocza scalają się w jednym bicie IRR, więc część tików przepada.",
            P(1193, handler0: 10000), ["handlerCycles", "pitDivisor"]),
        new("ocw3", "OCW3 IRR/ISR", "Procedura IRQ0 czyta przez OCW3 0Ah rejestr IRR (zamaskowane IRQ1 czeka: 02), a przez 0Bh rejestr ISR (01).",
            P(11932, mask: 2, ocw3: true), ["mask"]),
    ];

    protected override void OnReset() => Configure();

    protected override void OnStep(long cycles)
    {
        _rig.Run(cycles);
        Trace("IRR0", TraceKind.Digital, ClockHz, (_rig.Pic.RequestRegister & 1) != 0 ? 1 : 0);
        Trace("ISR0", TraceKind.Digital, ClockHz, (_rig.Pic.InServiceRegister & 1) != 0 ? 1 : 0);
        Trace("ISR1", TraceKind.Digital, ClockHz, (_rig.Pic.InServiceRegister & 2) != 0 ? 1 : 0);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "timer" => TimerChecks(values),
            "pending" => PendingChecks(values),
            "nested" => NestedChecks(values),
            "mask" => MaskChecks(values),
            "aeoi" => AutoEoiChecks(values),
            "seoi" => SpecificEoiChecks(values),
            "slow" => SlowChecks(values),
            "ocw3" => Ocw3Checks(values),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "irq1" && value != 0)
        {
            _rig.RequestIrq(1);
            Record("IRQ1", "IRQ1 żądanie (klawiatura)");
        }
        else if (key == "mask") _rig.Out(0x21, (byte)value);
        else if (key is "pitDivisor" or "handlerCycles" or "handler1Cycles" or "nested" or "autoEoi" or "specificEoi" or "ocw3") Configure();
    }

    // Migawka czyta rejestry PIC bez OCW3: zapis 0Ah/0Bh przez port zmieniłby to, co odczyta procedura na CPU.
    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var pic = _rig.Pic;
        var ticks = _rig.ReadWord(0, Isr.Count0);
        var keys = _rig.ReadWord(0, Isr.Count1);
        RegisterView[] registers =
        [
            new("IRR", 0, pic.RequestRegister), new("ISR", 0, pic.InServiceRegister), new("IMR", 1, pic.MaskRegister),
            new("INT8", 0, (byte)ticks, $"{ticks} przerwań"), new("INT9", 0, (byte)keys, $"{keys} przerwań")
        ];
        return Values["ocw3"] == 0 ? registers :
            [.. registers, new("IRR (CPU)", 0, _rig.Read(Isr.IrrRead), "OCW3 0Ah"), new("ISR (CPU)", 0, _rig.Read(Isr.IsrRead), "OCW3 0Bh")];
    }

    protected override IReadOnlyList<DemoLed> ReadLeds()
    {
        var pic = _rig.Pic;
        return
        [
            new("IRR0", (pic.RequestRegister & 1) != 0, LedColor.Amber),
            new("IRR1", (pic.RequestRegister & 2) != 0, LedColor.Amber),
            new("ISR0", (pic.InServiceRegister & 1) != 0, LedColor.Red),
            new("ISR1", (pic.InServiceRegister & 2) != 0, LedColor.Red)
        ];
    }

    private void Configure()
    {
        var values = Values;
        _rig = Isr.Build(values, out _);
        _rig.InterruptAcknowledged += vector => Record("INTA", $"INTA → wektor {vector:X2}");
        _rig.PortWritten += (port, value) =>
        {
            if (port == 0x20 && Probe.IsEoi(value)) Record("EOI", $"EOI {value:X2}h → ISR {_rig.Pic.InServiceRegister:X2}");
            else if (port == 0x21) Record("IMR", $"IMR ← {value:X2}");
        };
        _rig.Iret += () => Record("IRET", "IRET");
        Isr.Boot(_rig, values);
    }

    private static IEnumerable<DemoCheck> TimerChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(values);
        probe.RunSettled(CpuHz);
        var ticks = probe.Count0;
        var expected = PitHz / Divisor(values);
        yield return DemoCheck.Within("ISR IRQ0 na 8088: tiki w 1 s", expected, ticks, 1, "tików");
        yield return DemoCheck.True("INTA → wektor 08 dla każdego tiku", probe.Vectors.Count == ticks && probe.Vectors.All(static vector => vector == 0x08),
            $"{ticks} × 08", string.Join(" ", probe.Vectors.Distinct().Select(static vector => vector.ToString("X2", CultureInfo.InvariantCulture))) + $" ({probe.Vectors.Count})");
        yield return DemoCheck.True("EOI 20h z procedury po każdym tiku", probe.Eois.Count == ticks && probe.Eois.All(static eoi => eoi.Value == 0x20) && probe.Rig.Pic.InServiceRegister == 0,
            $"{ticks} × EOI 20h, ISR=00", $"{probe.Eois.Count} × EOI, ISR={probe.Rig.Pic.InServiceRegister:X2}");
        yield return DemoCheck.True("Inicjalizacja BIOS przez CPU", probe.Rig.Pic.VectorBase == 0x08 && probe.Rig.Pic.MaskRegister == 0,
            "ICW1=13, ICW2=08, ICW4=09, IMR=00", $"baza {probe.Rig.Pic.VectorBase:X2}, IMR={probe.Rig.Pic.MaskRegister:X2}");
    }

    private static IEnumerable<DemoCheck> PendingChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(values);
        probe.RunUntil(() => (probe.Rig.Pic.InServiceRegister & 1) != 0, CpuHz);
        probe.Rig.RequestIrq(1);
        probe.Rig.Run(Math.Max(200, (long)values["handlerCycles"] / 4));
        var irr = probe.Rig.Pic.RequestRegister;
        var isr = probe.Rig.Pic.InServiceRegister;
        var held = (irr & 2) != 0 && isr == 0x01 && !probe.Vectors.Contains((byte)0x09);
        yield return DemoCheck.True("IRQ1 czeka w IRR podczas procedury IRQ0", held, "IRR=02, ISR=01, bez INTA 09", $"IRR={irr:X2}, ISR={isr:X2}");

        probe.RunUntil(() => probe.Count1 > 0, CpuHz);
        probe.Settle();
        var eoi = probe.Log.IndexOf("EOI 20");
        var iret = probe.Log.IndexOf("IRET", Math.Max(eoi, 0));
        var inta9 = probe.Log.IndexOf("INTA 09");
        yield return DemoCheck.True("INTA → wektor 09 dopiero po EOI i IRET", eoi >= 0 && eoi < iret && iret < inta9, "EOI 20 → IRET → INTA 09", string.Join(", ", probe.Log.Take(6)));
        yield return DemoCheck.Equal("Procedura IRQ1 wykonana przez 8088", 1, (int)probe.Count1);
    }

    private static IEnumerable<DemoCheck> NestedChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = RunNested(values);
        yield return DemoCheck.True("IRQ0 przerywa procedurę IRQ1 (ISR=03)", probe.Acks.Any(static ack => ack.Vector == 0x08 && ack.IsrAfter == 0x03),
            "INTA 08 przy ISR=03", string.Join(" ", probe.Acks.Select(static ack => $"{ack.Vector:X2}/{ack.IsrAfter:X2}")));
        yield return DemoCheck.True("EOI w zagnieżdżonej procedurze IRQ0 zostawia ISR1", probe.Eois.Any(static eoi => eoi.Value == 0x20 && eoi.IsrAfter == 0x02),
            "EOI 20 → ISR=02", string.Join(" ", probe.Eois.Select(static eoi => $"{eoi.Value:X2}→{eoi.IsrAfter:X2}")));
        yield return DemoCheck.True("Obie procedury zakończone", probe.Count1 == 1 && probe.Count0 >= 1 && probe.Rig.Pic.InServiceRegister == 0,
            "INT9=1, INT8≥1, ISR=00", $"INT9={probe.Count1}, INT8={probe.Count0}, ISR={probe.Rig.Pic.InServiceRegister:X2}");
    }

    private static IEnumerable<DemoCheck> SpecificEoiChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = RunNested(values);
        yield return DemoCheck.True("EOI 60h kasuje tylko ISR0", probe.Eois.Any(static eoi => eoi.Value == 0x60 && eoi.IsrAfter == 0x02),
            "EOI 60 → ISR=02", string.Join(" ", probe.Eois.Select(static eoi => $"{eoi.Value:X2}→{eoi.IsrAfter:X2}")));
        yield return DemoCheck.True("EOI 61h kasuje ISR1", probe.Eois.Any(static eoi => eoi.Value == 0x61 && eoi.IsrAfter == 0x00),
            "EOI 61 → ISR=00", string.Join(" ", probe.Eois.Select(static eoi => $"{eoi.Value:X2}→{eoi.IsrAfter:X2}")));
        yield return DemoCheck.True("Tylko specyficzne EOI", probe.Eois.Count > 0 && probe.Eois.All(static eoi => eoi.Value is 0x60 or 0x61),
            "60h/61h", string.Join(" ", probe.Eois.Select(static eoi => eoi.Value.ToString("X2", CultureInfo.InvariantCulture)).Distinct()));
    }

    private static IEnumerable<DemoCheck> MaskChecks(IReadOnlyDictionary<string, double> values)
    {
        var period = Period(values);
        var probe = Probe.Start(values);
        probe.Rig.Run(3 * period);
        var blocked = probe.Count0 == 0 && probe.Vectors.Count == 0 && (probe.Rig.Pic.RequestRegister & 1) != 0 && probe.Rig.Pic.MaskRegister == 0x01;
        yield return DemoCheck.True("IMR=01 trzyma IRQ0 w IRR bez INTA", blocked, "IMR=01, IRR0=1, INT8=0", $"IMR={probe.Rig.Pic.MaskRegister:X2}, IRR={probe.Rig.Pic.RequestRegister:X2}, INT8={probe.Count0}");

        probe.Rig.RequestIrq(1);
        probe.RunSettled(2000);
        yield return DemoCheck.True("IRQ1 nie jest zamaskowane", probe.Count1 == 1 && probe.Vectors.SequenceEqual(new byte[] { 0x09 }), "INTA 09, INT9=1", $"INTA {string.Join(" ", probe.Vectors.Select(static vector => vector.ToString("X2", CultureInfo.InvariantCulture)))}, INT9={probe.Count1}");

        probe.Rig.Out(0x21, 0x00);
        probe.RunSettled(2000);
        yield return DemoCheck.Equal("Po zdjęciu maski czekające IRQ0 obsłużone", 1, (int)probe.Count0);

        var both = new Dictionary<string, double>(values) { ["mask"] = 0x03 };
        var priority = Probe.Start(both);
        priority.Rig.Run(period + 100);
        priority.Rig.RequestIrq(1);
        priority.Rig.Out(0x21, 0x00);
        priority.RunSettled(4000);
        yield return DemoCheck.True("Priorytet IRQ0 przed IRQ1", priority.Vectors.Take(2).SequenceEqual(new byte[] { 0x08, 0x09 }),
            "INTA 08, potem 09", string.Join(" ", priority.Vectors.Select(static vector => vector.ToString("X2", CultureInfo.InvariantCulture))));
    }

    private static IEnumerable<DemoCheck> AutoEoiChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(values);
        probe.RunSettled(5 * Period(values) + 1000);
        // 5 okresów + zbocze OUT0 przy zapisie trybu (jak na prawdziwym PC: pierwsze IRQ0 zaraz po programowaniu PIT).
        yield return DemoCheck.True("Auto-EOI: procedura IRQ0 liczy każde zbocze PIT", probe.Count0 == probe.PitEdges && probe.Count0 is >= 5 and <= 6,
            $"{probe.PitEdges} (5–6)", $"{probe.Count0}");
        yield return DemoCheck.True("ISR puste już po INTA", probe.Acks.Count > 0 && probe.Acks.All(static ack => ack.IsrAfter == 0), "ISR=00 po każdym INTA",
            string.Join(" ", probe.Acks.Select(static ack => ack.IsrAfter.ToString("X2", CultureInfo.InvariantCulture)).Distinct()));
        yield return DemoCheck.Equal("Procedura nie wysyła EOI", 0, probe.Eois.Count);
    }

    private static IEnumerable<DemoCheck> SlowChecks(IReadOnlyDictionary<string, double> values)
    {
        var runCycles = 50 * Period(values);
        var slow = Probe.Start(values);
        slow.RunSettled(runCycles);
        yield return DemoCheck.True("Długa procedura gubi tiki PIT", slow.Count0 > 0 && slow.Count0 < slow.PitEdges, $"obsłużone < {slow.PitEdges} zboczy PIT", $"{slow.Count0} obsłużonych");

        var fast = Probe.Start(new Dictionary<string, double>(values) { ["handlerCycles"] = 0 });
        fast.RunSettled(runCycles);
        yield return DemoCheck.Equal("Krótka procedura obsługuje każdy tik", fast.PitEdges, (int)fast.Count0);
    }

    private static IEnumerable<DemoCheck> Ocw3Checks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(values);
        probe.RunUntil(() => probe.Count0 > 0, 2 * Period(values));
        probe.Settle();
        yield return DemoCheck.Equal("OCW3 0Ah: procedura czyta IRR=02", (byte)0x02, probe.Rig.Read(Isr.IrrRead));
        yield return DemoCheck.Equal("OCW3 0Bh: procedura czyta ISR=01", (byte)0x01, probe.Rig.Read(Isr.IsrRead));
    }

    private static Probe RunNested(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(values);
        probe.Rig.RequestIrq(1);
        probe.RunUntil(() => probe.Count1 > 0 && probe.Rig.Pic.InServiceRegister == 0, CpuHz);
        probe.Settle();
        return probe;
    }

    private static int Divisor(IReadOnlyDictionary<string, double> values) => (int)values["pitDivisor"];
    private static long Period(IReadOnlyDictionary<string, double> values) => (long)Divisor(values) * Pit8253.InputClockDivider;

    private static Dictionary<string, double> P(int divisor, int mask = 0, int handler0 = 0, int handler1 = 0, bool nested = false, bool autoEoi = false, bool specificEoi = false, bool ocw3 = false) => new()
    {
        ["pitDivisor"] = divisor, ["mask"] = mask, ["handlerCycles"] = handler0, ["handler1Cycles"] = handler1,
        ["nested"] = nested ? 1 : 0, ["autoEoi"] = autoEoi ? 1 : 0, ["specificEoi"] = specificEoi ? 1 : 0, ["ocw3"] = ocw3 ? 1 : 0,
    };

    /// <summary>Rig z programem i PIT, z zapisem tego, co zrobił CPU (INTA, EOI, IRET) — do sprawdzeń i testów.</summary>
    private sealed class Probe
    {
        private readonly Pc8088Observer _observer;
        private Probe(Pc8088Observer observer) => _observer = observer;
        public Pc8088Rig Rig => _observer.Rig;
        public List<byte> Vectors => _observer.Vectors;
        public List<(byte Vector, byte IsrAfter)> Acks => _observer.Acks;
        public List<(ushort Port, byte Value, byte IsrAfter)> Eois => _observer.Eois;
        public List<string> Log => _observer.Log;
        public int PitEdges { get; private set; }
        public ushort Count0 => Rig.ReadWord(0, Isr.Count0);
        public ushort Count1 => Rig.ReadWord(0, Isr.Count1);

        public static bool IsEoi(byte value) => Pc8088Observer.IsEoi(value);

        public static Probe Start(IReadOnlyDictionary<string, double> values)
        {
            var rig = Isr.Build(values, out var pit);
            var probe = new Probe(new Pc8088Observer(rig));
            pit.Channel0OutputChanged += high => { if (high) probe.PitEdges++; };
            Isr.Boot(rig, values);
            return probe;
        }

        public void RunUntil(Func<bool> condition, long limit)
        {
            for (long done = 0; done < limit && !condition();) done += Rig.Run(16);
        }

        /// <summary>Doczekuje, aż CPU wróci do HLT w pętli głównej (żadna procedura nie jest w połowie).</summary>
        public void Settle() => RunUntil(() => Rig.Cpu.Halted, 2_000_000);

        public void RunSettled(long cycles) { Rig.Run(cycles); Settle(); }
    }

    /// <summary>Program 8088 ręcznie zasemblowany; adresy w segmencie 0000.</summary>
    private static class Isr
    {
        public const ushort Main = 0x1000, Irq0 = 0x1100, Irq1 = 0x1200;
        public const ushort Count0 = 0x0600, Count1 = 0x0602, IrrRead = 0x0604, IsrRead = 0x0605;
        private const int LoopCycles = 17; // LOOP skok wykonany na 8088

        public static Pc8088Rig Build(IReadOnlyDictionary<string, double> values, out Pit8253 pit)
        {
            var rig = new Pc8088Rig();
            var timer = new Pit8253();
            timer.Channel0OutputChanged += high => { if (high) rig.RequestIrq(0); };
            rig.Map(0x40, 4, timer);
            var autoEoi = values["autoEoi"] != 0;
            var specific = values["specificEoi"] != 0;
            rig.Load(0, Main, MainProgram(autoEoi ? (byte)0x0B : (byte)0x09, (byte)values["mask"], (int)values["pitDivisor"]));
            rig.Load(0, Irq0, Handler(Count0, sti: false, values["ocw3"] != 0, (int)values["handlerCycles"], autoEoi ? null : specific ? (byte)0x60 : (byte)0x20));
            rig.Load(0, Irq1, Handler(Count1, values["nested"] != 0, ocw3: false, (int)values["handler1Cycles"], autoEoi ? null : specific ? (byte)0x61 : (byte)0x20));
            rig.SetVector(0x08, 0, Irq0);
            rig.SetVector(0x09, 0, Irq1);
            rig.Cpu.JumpFar(0, Main);
            pit = timer;
            return rig;
        }

        /// <summary>Program do STI (inicjalizacja PIC/PIT); ICW1 czyści IRR, więc IRQ1 scenariusza OCW3 zgłaszamy dopiero po niej.</summary>
        public static void Boot(Pc8088Rig rig, IReadOnlyDictionary<string, double> values)
        {
            for (var guard = 0; guard < 1000 && !rig.Cpu.InterruptsEnabled; guard++) rig.Run(1);
            if (values["ocw3"] != 0) rig.RequestIrq(1);
        }

        /// <summary>Inicjalizacja jak BIOS XT, potem STI i pętla HLT.</summary>
        public static byte[] MainProgram(byte icw4, byte imr, int divisor)
        {
            var count = (ushort)(divisor & 0xFFFF); // 65536 → 0000h
            return
            [
                0xFA,                   // 1000 CLI
                0x31, 0xC0,             // 1001 XOR AX,AX
                0x8E, 0xD8,             // 1003 MOV DS,AX
                0x8E, 0xD0,             // 1005 MOV SS,AX
                0xBC, 0x00, 0x0F,       // 1007 MOV SP,0F00h
                0xB0, 0x13,             // 100A MOV AL,13h      ICW1: zbocze, pojedynczy, ICW4
                0xE6, 0x20,             // 100C OUT 20h,AL
                0xB0, 0x08,             // 100E MOV AL,08h      ICW2: wektory 08h–0Fh
                0xE6, 0x21,             // 1010 OUT 21h,AL
                0xB0, icw4,             // 1012 MOV AL,icw4     ICW4: 09h (8086, buforowany) / 0Bh (+auto-EOI)
                0xE6, 0x21,             // 1014 OUT 21h,AL
                0xB0, imr,              // 1016 MOV AL,imr      OCW1: IMR
                0xE6, 0x21,             // 1018 OUT 21h,AL
                0xB0, 0x36,             // 101A MOV AL,36h      PIT: kanał 0, lo/hi, tryb 3
                0xE6, 0x43,             // 101C OUT 43h,AL
                0xB0, (byte)count,      // 101E MOV AL,lo
                0xE6, 0x40,             // 1020 OUT 40h,AL
                0xB0, (byte)(count >> 8), // 1022 MOV AL,hi
                0xE6, 0x40,             // 1024 OUT 40h,AL
                0xFB,                   // 1026 STI
                0xF4,                   // 1027 HLT
                0xEB, 0xFD,             // 1028 JMP 1027h
            ];
        }

        /// <summary>Procedura: licznik w RAM, opcjonalnie STI, odczyt IRR/ISR przez OCW3, pętla opóźnienia i EOI; IRET.</summary>
        public static byte[] Handler(ushort counter, bool sti, bool ocw3, int delayCycles, byte? eoi)
        {
            var code = new List<byte> { 0x50 };                                   // PUSH AX
            code.AddRange([0xFF, 0x06, (byte)counter, (byte)(counter >> 8)]);      // INC WORD [counter]
            if (sti) code.Add(0xFB);                                              // STI (zagnieżdżenie)
            if (ocw3)
            {
                code.AddRange([0xB0, 0x0A, 0xE6, 0x20]);                          // MOV AL,0Ah / OUT 20h,AL   OCW3: czytaj IRR
                code.AddRange([0xE4, 0x20]);                                      // IN AL,20h
                code.AddRange([0xA2, (byte)(IrrRead & 0xFF), (byte)(IrrRead >> 8)]);       // MOV [0604h],AL
                code.AddRange([0xB0, 0x0B, 0xE6, 0x20]);                          // MOV AL,0Bh / OUT 20h,AL   OCW3: czytaj ISR
                code.AddRange([0xE4, 0x20]);                                      // IN AL,20h
                code.AddRange([0xA2, (byte)(IsrRead & 0xFF), (byte)(IsrRead >> 8)]);       // MOV [0605h],AL
            }
            if (delayCycles > 0)
            {
                var loops = (ushort)Math.Clamp(delayCycles / LoopCycles, 1, 0xFFFF);
                code.Add(0x51);                                                   // PUSH CX
                code.AddRange([0xB9, (byte)loops, (byte)(loops >> 8)]);           // MOV CX,loops
                code.AddRange([0xE2, 0xFE]);                                      // LOOP $ (do siebie)
                code.Add(0x59);                                                   // POP CX
            }
            if (eoi is { } command) code.AddRange([0xB0, command, 0xE6, 0x20]);   // MOV AL,eoi / OUT 20h,AL   OCW2
            code.Add(0x58);                                                       // POP AX
            code.Add(0xCF);                                                       // IRET
            return [.. code];
        }
    }
}
