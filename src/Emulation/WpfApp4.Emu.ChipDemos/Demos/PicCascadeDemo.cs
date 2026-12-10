using System.Globalization;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Kaskada AT: master 8259A (IRQ0–7) i slave (IRQ8–15) przez IRQ2 mastera na prawdziwym 8088 (<see cref="Pc8088Rig"/>).
/// Program inicjalizuje oba układy jak BIOS AT, procedury IRQ0 i IRQ8/IRQ14 liczą przerwania w RAM, wysyłają EOI
/// (slave: A0h, potem master: 20h) i kończą się IRET — wszystko wykonuje CPU, demo tylko zgłasza IRQ.
/// </summary>
public sealed class PicCascadeDemo : ChipDemo
{
    private const long CpuHz = 4_772_727;
    private Pc8088Rig _rig = Isr.Build(0);
    private int _irq = 14;

    public override string Id => "pic.cascade";
    public override string Chip => "Dwa Intel 8259A + 8088";
    public override string Group => "IBM PC";
    public override string Title => "PIC 8259 — kaskada AT";
    public override string Description => "Slave przez IRQ2 mastera: prawdziwy 8088 obsługuje IRQ8/IRQ14 procedurą z EOI do slave (A0h) i master (20h), a IRQ0 z EOI do mastera.";
    public override long ClockHz => CpuHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("irq", "IRQ źródła", DemoParameterKind.Choice, 14, 0, 15, Choices: [new(0, "0 master"), new(1, "1 klawiatura"), new(8, "8 RTC"), new(14, "14 HDD")]),
        new("request", "Zgłoś IRQ", DemoParameterKind.Action, 0),
        new("slaveMask", "Maska slave (A1h)", DemoParameterKind.Number, 0, 0, 255),
        new("masterMask", "Maska master (21h)", DemoParameterKind.Number, 0, 0, 255),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("irq14", "IRQ14 przez IRQ2 (podwójne EOI)", "Slave zgłasza IRQ14 na linii IRQ2 mastera; procedura 8088 dostaje wektor 76h, wysyła EOI do slave (A0h) i master (20h) i wraca IRET.",
            P(14), ["irq", "request"]),
        new("irq8", "RTC IRQ8", "IRQ8 (zegar czasu rzeczywistego) to pierwsza linia slave: wektor 70h i ten sam schemat EOI do obu układów.",
            P(8), ["irq", "request"]),
        new("slaveMask", "Maska slave IRQ14", "IMR slave (A1h) = 40h blokuje IRQ14: linia zostaje w IRR slave bez INTA; po zdjęciu maski wektor 76h.",
            P(14, slaveMask: 0x40), ["slaveMask", "request"]),
        new("masterMask", "Maska IRQ2 mastera", "IMR mastera (21h) = 04h maskuje linię kaskady: żadne IRQ8–15 nie dochodzi do CPU, choć slave je trzyma w IRR; po zdjęciu maski dostaje wektor 76h.",
            P(14, masterMask: 0x04), ["masterMask", "request"]),
        new("priority", "IRQ0 przed kaskadą", "Test zgłasza IRQ0 i IRQ14 razem: master obsługuje IRQ0 (INTA 08, EOI do mastera), potem kaskada (INTA 76).",
            P(0), ["irq", "request"]),
    ];

    protected override void OnReset()
    {
        _irq = (int)Values["irq"];
        Configure();
    }

    protected override void OnStep(long cycles) => _rig.Run(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "irq") { _irq = (int)value; return; }
        if (key == "slaveMask") { _rig.Out(0xA1, (byte)value); return; }
        if (key == "masterMask") { _rig.Out(0x21, (byte)value); return; }
        if (key == "request" && value != 0)
        {
            _rig.RequestIrq(_irq);
            Record("IRR", $"IRQ{_irq} zgłoszone");
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "irq14" => SlaveIrqChecks(14, 0x76),
            "irq8" => SlaveIrqChecks(8, 0x70),
            "slaveMask" => SlaveMaskChecks(values),
            "masterMask" => MasterMaskChecks(values),
            "priority" => PriorityChecks(),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var master = _rig.Pic;
        var slave = _rig.Slave!;
        var masterCount = _rig.ReadWord(0, Isr.MasterCounter);
        var slaveCount = _rig.ReadWord(0, Isr.SlaveCounter);
        return
        [
            new("M-IRR", 0x20, master.RequestRegister), new("M-ISR", 0x20, master.InServiceRegister), new("M-IMR", 0x21, master.MaskRegister),
            new("S-IRR", 0xA0, slave.RequestRegister), new("S-ISR", 0xA0, slave.InServiceRegister), new("S-IMR", 0xA1, slave.MaskRegister),
            new("MASTER", 0, (byte)masterCount, $"{masterCount} przerwań"), new("SLAVE", 0, (byte)slaveCount, $"{slaveCount} przerwań"),
        ];
    }

    protected override IReadOnlyList<DemoLed> ReadLeds() =>
    [new("MASTER", _rig.Pic.InterruptPending, LedColor.Amber), new("SLAVE", _rig.Slave!.InterruptPending, LedColor.Red)];

    private void Configure()
    {
        _rig = Isr.Build((byte)Values["slaveMask"]);
        _rig.Out(0x21, (byte)Values["masterMask"]);
        _rig.InterruptAcknowledged += vector => Record("INTA", $"INTA → wektor {vector:X2}");
        _rig.PortWritten += (port, value) =>
        {
            if (port is (0x20 or 0xA0) && Pc8088Observer.IsEoi(value)) Record("EOI", $"EOI {value:X2}h → {(port == 0xA0 ? "slave" : "master")}");
        };
        _rig.Iret += () => Record("IRET", "IRET");
    }

    private static IEnumerable<DemoCheck> SlaveIrqChecks(int irq, byte vector)
    {
        var probe = Probe.Start(0);
        probe.Rig.RequestIrq(irq);
        probe.RunSettled(2000);
        yield return DemoCheck.True($"IRQ{irq} przez kaskadę do wektora {vector:X2}h na 8088", probe.Vectors.SequenceEqual(new[] { vector }) && probe.SlaveCount == 1,
            $"INTA {vector:X2}, procedura slave = 1", $"INTA {Hex(probe.Vectors)}, slave={probe.SlaveCount}");
        yield return DemoCheck.True("EOI do slave (A0h) i master (20h) przed IRET", probe.Log.Take(4).SequenceEqual(new[] { $"INTA {vector:X2}", "EOI S20", "EOI 20", "IRET" }),
            $"INTA {vector:X2} → EOI S20 → EOI 20 → IRET", string.Join(" → ", probe.Log.Take(4)));
        yield return DemoCheck.True("EOI kasuje ISR slave i master", probe.Rig.Pic.InServiceRegister == 0 && probe.Rig.Slave!.InServiceRegister == 0 && probe.Rig.Pic.RequestRegister == 0 && probe.Rig.Slave.RequestRegister == 0,
            "ISR master=00, slave=00, IRR=00", IsrState(probe.Rig));
    }

    private static IEnumerable<DemoCheck> SlaveMaskChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start((byte)values["slaveMask"]);
        probe.Rig.RequestIrq(14);
        probe.RunSettled(2000);
        var blocked = probe.Vectors.Count == 0 && probe.SlaveCount == 0 && (probe.Rig.Slave!.RequestRegister & 0x40) != 0;
        yield return DemoCheck.True("Maska slave blokuje IRQ14 bez INTA", blocked, "INTA 0, IRR slave = 40, procedura = 0",
            $"INTA {probe.Vectors.Count}, IRR slave={probe.Rig.Slave!.RequestRegister:X2}, procedura={probe.SlaveCount}");

        probe.Rig.Out(0xA1, 0x00);
        probe.RunSettled(2000);
        yield return DemoCheck.True("Po zdjęciu maski wektor 76h i procedura 8088", probe.Vectors.SequenceEqual(new byte[] { 0x76 }) && probe.SlaveCount == 1,
            "INTA 76, procedura = 1", $"INTA {Hex(probe.Vectors)}, procedura={probe.SlaveCount}");
    }

    private static IEnumerable<DemoCheck> MasterMaskChecks(IReadOnlyDictionary<string, double> values)
    {
        var probe = Probe.Start(0);
        probe.Rig.Out(0x21, (byte)values["masterMask"]);
        probe.Rig.RequestIrq(14);
        probe.RunSettled(2000);
        var blocked = probe.Vectors.Count == 0 && probe.SlaveCount == 0 && (probe.Rig.Slave!.RequestRegister & 0x40) != 0 && (probe.Rig.Pic.RequestRegister & 0x04) != 0;
        yield return DemoCheck.True("Maska IRQ2 mastera blokuje całą kaskadę", blocked, "INTA 0, IRR slave = 40, IRR master = 04",
            $"INTA {probe.Vectors.Count}, IRR slave={probe.Rig.Slave!.RequestRegister:X2}, IRR master={probe.Rig.Pic.RequestRegister:X2}");

        probe.Rig.Out(0x21, 0x00);
        probe.RunSettled(2000);
        yield return DemoCheck.True("Po zdjęciu maski IRQ2 wektor 76h i podwójne EOI", probe.Vectors.SequenceEqual(new byte[] { 0x76 }) && probe.SlaveCount == 1 && probe.Rig.Pic.InServiceRegister == 0 && probe.Rig.Slave!.InServiceRegister == 0,
            "INTA 76, procedura = 1, ISR = 00", $"INTA {Hex(probe.Vectors)}, procedura={probe.SlaveCount}, {IsrState(probe.Rig)}");
    }

    private static IEnumerable<DemoCheck> PriorityChecks()
    {
        var probe = Probe.Start(0);
        probe.Rig.RequestIrq(0);
        probe.Rig.RequestIrq(14);
        probe.RunSettled(4000);
        yield return DemoCheck.True("Priorytet master IRQ0 przed kaskadą slave", probe.Vectors.SequenceEqual(new byte[] { 0x08, 0x76 }),
            "08h, potem 76h", Hex(probe.Vectors));
        yield return DemoCheck.True("Obie procedury wykonane przez 8088, ISR pusty", probe.MasterCount == 1 && probe.SlaveCount == 1 && probe.Rig.Pic.InServiceRegister == 0 && probe.Rig.Slave!.InServiceRegister == 0,
            "IRQ0=1, IRQ14=1, ISR=00", $"master={probe.MasterCount}, slave={probe.SlaveCount}, {IsrState(probe.Rig)}");
    }

    private static string Hex(IEnumerable<byte> values) => string.Join(" ", values.Select(static value => value.ToString("X2", CultureInfo.InvariantCulture)));

    private static string IsrState(Pc8088Rig rig) => $"M-ISR={rig.Pic.InServiceRegister:X2} S-ISR={rig.Slave!.InServiceRegister:X2}";

    private static Dictionary<string, double> P(int irq, int slaveMask = 0, int masterMask = 0) => new() { ["irq"] = irq, ["slaveMask"] = slaveMask, ["masterMask"] = masterMask };

    /// <summary>Rig z programem i zapisem tego, co zrobił CPU (INTA, EOI, IRET) — do sprawdzeń.</summary>
    private sealed class Probe
    {
        private Probe(Pc8088Observer observer) => Observer = observer;
        public Pc8088Observer Observer { get; }
        public Pc8088Rig Rig => Observer.Rig;
        public List<byte> Vectors => Observer.Vectors;
        public List<string> Log => Observer.Log;
        public ushort MasterCount => Rig.ReadWord(0, Isr.MasterCounter);
        public ushort SlaveCount => Rig.ReadWord(0, Isr.SlaveCounter);

        public static Probe Start(byte slaveMask) => new(new Pc8088Observer(Isr.Build(slaveMask)));

        /// <summary>Po zdarzeniu CPU wraca do HLT w pętli głównej (żadna procedura nie jest w połowie).</summary>
        public void RunSettled(long cycles)
        {
            Rig.Run(cycles);
            for (var guard = 0; guard < 2_000_000 && !Rig.Cpu.Halted; guard += 16) Rig.Run(16);
        }
    }

    /// <summary>Program 8088 zasemblowany ręcznie (sprawdzony objdump -m i8086); adresy w segmencie 0000.</summary>
    private static class Isr
    {
        public const ushort Main = 0x1000, SlaveHandler = 0x1100, MasterHandler = 0x1200;
        public const ushort SlaveCounter = 0x0600, MasterCounter = 0x0602;

        public static Pc8088Rig Build(byte slaveMask)
        {
            var rig = new Pc8088Rig(cascade: true);
            rig.Load(0, Main, MainProgram);
            rig.Load(0, SlaveHandler, SlaveProgram);
            rig.Load(0, MasterHandler, MasterProgram);
            rig.SetVector(0x08, 0, MasterHandler);
            for (byte vector = 0x70; vector <= 0x77; vector++) rig.SetVector(vector, 0, SlaveHandler);
            rig.Cpu.JumpFar(0, Main);
            for (var guard = 0; guard < 1000 && !rig.Cpu.InterruptsEnabled; guard++) rig.Run(1);
            rig.Out(0xA1, slaveMask); // maska slave po inicjalizacji (jak wpis z panelu)
            return rig;
        }

        /// <summary>Inicjalizacja AT jak BIOS: master ICW1 11h, ICW2 08h, ICW3 04h (slave na IRQ2), ICW4 01h; slave ICW1 11h, ICW2 70h, ICW3 02h, ICW4 01h; IMR=00; STI; HLT.</summary>
        private static readonly byte[] MainProgram =
        [
            0xFA,                   // 1000 CLI
            0x31, 0xC0,             // 1001 XOR AX,AX
            0x8E, 0xD8,             // 1003 MOV DS,AX
            0x8E, 0xD0,             // 1005 MOV SS,AX
            0xBC, 0x00, 0x0F,       // 1007 MOV SP,0F00h
            0xB0, 0x11, 0xE6, 0x20, // 100A MOV AL,11h / OUT 20h,AL   master ICW1
            0xB0, 0x08, 0xE6, 0x21, // 100E MOV AL,08h / OUT 21h,AL   master ICW2: wektory 08h–0Fh
            0xB0, 0x04, 0xE6, 0x21, // 1012 MOV AL,04h / OUT 21h,AL   master ICW3: slave na IRQ2
            0xB0, 0x01, 0xE6, 0x21, // 1016 MOV AL,01h / OUT 21h,AL   master ICW4: 8086
            0xB0, 0x11, 0xE6, 0xA0, // 101A MOV AL,11h / OUT A0h,AL   slave ICW1
            0xB0, 0x70, 0xE6, 0xA1, // 101E MOV AL,70h / OUT A1h,AL   slave ICW2: wektory 70h–77h
            0xB0, 0x02, 0xE6, 0xA1, // 1022 MOV AL,02h / OUT A1h,AL   slave ICW3: identyfikator kaskady 2
            0xB0, 0x01, 0xE6, 0xA1, // 1026 MOV AL,01h / OUT A1h,AL   slave ICW4: 8086
            0x30, 0xC0,             // 102A XOR AL,AL
            0xE6, 0x21,             // 102C OUT 21h,AL               master IMR=00
            0xE6, 0xA1,             // 102E OUT A1h,AL               slave IMR=00
            0xFB,                   // 1030 STI
            0xF4,                   // 1031 HLT
            0xEB, 0xFD,             // 1032 JMP 1031h
        ];

        /// <summary>Procedura IRQ8/IRQ14 (wektory 70h–77h): licznik, EOI do slave i master, IRET.</summary>
        private static readonly byte[] SlaveProgram =
        [
            0x50,                   // 1100 PUSH AX
            0xFF, 0x06, 0x00, 0x06, // 1101 INC WORD [0600h]
            0xB0, 0x20,             // 1105 MOV AL,20h
            0xE6, 0xA0,             // 1107 OUT A0h,AL              EOI do slave
            0xE6, 0x20,             // 1109 OUT 20h,AL              EOI do mastera (linia IRQ2)
            0x58,                   // 110B POP AX
            0xCF,                   // 110C IRET
        ];

        /// <summary>Procedura IRQ0 (wektor 08h): licznik, EOI do mastera, IRET.</summary>
        private static readonly byte[] MasterProgram =
        [
            0x50,                   // 1200 PUSH AX
            0xFF, 0x06, 0x02, 0x06, // 1201 INC WORD [0602h]
            0xB0, 0x20,             // 1205 MOV AL,20h
            0xE6, 0x20,             // 1207 OUT 20h,AL              EOI do mastera
            0x58,                   // 1209 POP AX
            0xCF,                   // 120A IRET
        ];
    }
}
