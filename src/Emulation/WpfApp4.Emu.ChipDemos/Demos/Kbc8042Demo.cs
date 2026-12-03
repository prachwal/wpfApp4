using System.Globalization;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Klawiatura AT: 8042 (port 60h/64h) na prawdziwym 8088 (<see cref="Pc8088Rig"/>). IRQ1 z 8042 idzie przez PIC do procedury INT 9,
/// która czyta 60h, zapisuje bajt w pierścieniu w RAM i wysyła EOI — wszystko wykonuje CPU.
/// </summary>
public sealed class Kbc8042Demo : ChipDemo
{
    private const long CpuHz = 4_772_727;
    private Pc8088Rig _rig = new();
    private Kbc8042 _kbc = new();

    public override string Id => "kbc.8042";
    public override string Chip => "Intel 8042 + klawiatura AT";
    public override string Group => "IBM PC";
    public override string Title => "8042 — klawiatura AT";
    public override string Description => "Wysyła kody klawiszy set 2, opcjonalnie tłumaczy je na set 1; IRQ1 idzie do procedury INT 9 na 8088, która czyta port 60h.";
    public override long ClockHz => CpuHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("translate", "Tłumacz set 2 → set 1", DemoParameterKind.Toggle, 0),
        new("irq", "IRQ1", DemoParameterKind.Toggle, 1),
        new("key", "Kod set 2 (A)", DemoParameterKind.Number, 0x1C, 0, 255),
        new("extended", "Prefiks E0", DemoParameterKind.Toggle, 0),
        new("send", "Wyślij make/break", DemoParameterKind.Action, 0),
        new("reset", "Reset klawiatury (FF)", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("bat", "Reset klawiatury (FF → FA AA)", "Komenda FFh do klawiatury: ACK FAh od razu, BAT AAh po ok. 0,5 s; oba bajty czytane z 60h.",
            ParameterKeys: ["reset"]),
        new("set2", "Protokół set 2 (make/break)", "Klawisz 1Ch bez tłumaczenia: make 1C, break F0 1C; procedura INT 9 czyta oba bajty z 60h.",
            P(translate: 0, irq: 1), ["key", "send"]),
        new("int9", "Translacja set 1 i INT 9", "8042 tłumaczy set 2 na set 1 (1Ch → 1Eh, break 9Eh) i zgłasza IRQ1; procedura INT 9 na 8088 czyta 60h i zapisuje bajty w buforze w RAM.",
            P(translate: 1, irq: 1), ["key", "send"]),
        new("led", "Komenda LED ED", "Komenda EDh z parametrem: ACK FAh na obu bajtach, wskaźniki LED=5 (Scroll i Caps). Sprawdzane na samym 8042, bez ręcznej ingerencji.",
            ParameterKeys: []),
        new("e0", "Prefiks E0 (klawisz rozszerzony)", "Strzałka w górę (E0 75h) w set 2: make E0 75, break E0 F0 75; bez tłumaczenia.",
            P(translate: 0, irq: 1, key: 0x75, extended: 1), ["key", "extended", "send"]),
    ];

    protected override void OnReset() => Configure();

    protected override void OnStep(long cycles) => _rig.Run(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is "translate" or "irq")
        {
            Configure();
            return;
        }
        if (value == 0) return;
        if (key == "reset")
        {
            _kbc.Out(0x60, 0xFF);
            Record("RESET", "FF → klawiatura; ACK i BAT czyta procedura INT 9");
        }
        else if (key == "send")
        {
            var sent = _kbc.TrySendKeyTap((byte)Values["key"], extended: Values["extended"] != 0);
            Record("SCAN", sent ? "make/break w buforze 8042; INT 9 czyta 60h" : $"odrzucone: {_kbc.LastRejectReason}");
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "bat" => BatChecks(),
            "set2" => Set2Checks(),
            "int9" => Int9Checks(),
            "led" => LedChecks(),
            "e0" => E0Checks(),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var count = _rig.ReadWord(0, Isr.Count);
        return
        [
            new("STATUS", 0x64, _kbc.In(0x64)),
            new("COMMAND", 0, _kbc.CommandByte),
            new("SCAN", 0, _kbc.KeyboardScanSet),
            new("LED", 0, _kbc.LedState),
            new("OUT", 0, (byte)_kbc.BufferedOutputCount, $"{_kbc.BufferedOutputCount} B"),
            new("INT9", 0, (byte)count, $"{count} przerwań"),
        ];
    }

    protected override IReadOnlyList<DemoLed> ReadLeds() =>
    [
        new("Scroll", (_kbc.LedState & 1) != 0, LedColor.Green),
        new("Num", (_kbc.LedState & 2) != 0, LedColor.Green),
        new("Caps", (_kbc.LedState & 4) != 0, LedColor.Green),
        new("IRQ1", ((_rig.Pic.RequestRegister | _rig.Pic.InServiceRegister) & 2) != 0, LedColor.Amber),
    ];

    private void Configure()
    {
        _rig = Isr.Build(Values["translate"] != 0, Values["irq"] != 0, out _kbc);
        _rig.InterruptAcknowledged += vector => Record("INT", $"INTA → wektor {vector:X2} (INT 9)");
        _rig.Iret += () => Record("IRET", "IRET");
    }

    private static Dictionary<string, double> P(int translate, int irq, int key = 0x1C, int extended = 0) =>
        new() { ["translate"] = translate, ["irq"] = irq, ["key"] = key, ["extended"] = extended };

    private static IEnumerable<DemoCheck> BatChecks()
    {
        var reset = Drained(new Kbc8042());
        reset.Out(0x60, 0xFF);
        var resetAck = Read(reset); var bat = Read(reset);
        yield return DemoCheck.True("Reset klawiatury i BAT", resetAck == 0xFA && bat == 0xAA,
            "ACK FA, BAT AA", $"ACK={resetAck:X2}, BAT={bat:X2}");
    }

    private static IEnumerable<DemoCheck> Set2Checks()
    {
        var set2 = Drained(new Kbc8042());
        var makeAccepted = set2.TrySendKey(0x1C, pressed: true);
        var make = Read(set2);
        var breakAccepted = set2.TrySendKey(0x1C, pressed: false);
        var breakPrefix = Read(set2);
        var breakCode = Read(set2);
        yield return DemoCheck.True("Set 2 make/break", makeAccepted && breakAccepted && make == 0x1C && breakPrefix == 0xF0 && breakCode == 0x1C,
            "1C, F0 1C", $"{make:X2}, {breakPrefix:X2} {breakCode:X2}");
    }

    private static IEnumerable<DemoCheck> Int9Checks()
    {
        var irqs = 0;
        var translated = Drained(new Kbc8042(() => irqs++));
        translated.Out(0x64, 0x60); translated.Out(0x60, 0x41); // IRQ1 + translacja set 2 → set 1
        var translatedMake = translated.TrySendKey(0x1C, pressed: true) && Read(translated) == 0x1E;
        var translatedBreak = translated.TrySendKey(0x1C, pressed: false) && Read(translated) == 0x9E;
        yield return DemoCheck.True("Translacja set 1 i IRQ1", translatedMake && translatedBreak && irqs == 2,
            "make 1E, break 9E, 2 IRQ", $"make={translatedMake}, break={translatedBreak}, IRQ={irqs}");

        // Ten sam przebieg na prawdziwym 8088: IRQ1 → INT 9 → IN 60h → bufor w RAM → EOI → IRET.
        var rig = Isr.Build(translate: true, irq: true, out var kbc);
        var observer = new Pc8088Observer(rig);
        var sent = kbc.TrySendKeyTap(0x1C);
        for (var done = 0L; done < 200_000 && rig.ReadWord(0, Isr.Count) < 2; done += rig.Run(64)) { }
        var ring = new[] { rig.Read(Isr.Ring), rig.Read(Isr.Ring + 1) };
        yield return DemoCheck.True("INT 9 na 8088 czyta 60h i zapisuje set 1 w buforze", sent && rig.ReadWord(0, Isr.Count) == 2 && ring.SequenceEqual(new byte[] { 0x1E, 0x9E }),
            "bufor 1E 9E, licznik 2", $"bufor {Hex(ring)}, licznik {rig.ReadWord(0, Isr.Count)}");
        yield return DemoCheck.True("Dwa INT 9 z EOI i IRET, ISR pusty", observer.Vectors.SequenceEqual(new byte[] { 0x09, 0x09 }) && observer.Eois.Count == 2 && rig.Pic.InServiceRegister == 0,
            "INTA 09 × 2, EOI × 2, ISR=00", $"INTA {Hex(observer.Vectors)}, EOI={observer.Eois.Count}, ISR={rig.Pic.InServiceRegister:X2}");
    }

    private static IEnumerable<DemoCheck> LedChecks()
    {
        var leds = Drained(new Kbc8042());
        leds.Out(0x60, 0xED); var ledAck = Read(leds);
        leds.Out(0x60, 0x05); var ledDataAck = Read(leds);
        yield return DemoCheck.True("Komenda LED ED", ledAck == 0xFA && ledDataAck == 0xFA && leds.LedState == 5,
            "ACK FA, LED=5", $"ACK={ledAck:X2}/{ledDataAck:X2}, LED={leds.LedState}");
    }

    private static IEnumerable<DemoCheck> E0Checks()
    {
        var extended = Drained(new Kbc8042());
        var sent = extended.TrySendKeyTap(0x75, extended: true);
        var bytes = Enumerable.Range(0, 5).Select(_ => Read(extended)).ToArray();
        yield return DemoCheck.True("Prefiks E0 przed kodem klawisza (make i break)", sent && bytes.SequenceEqual(new byte[] { 0xE0, 0x75, 0xE0, 0xF0, 0x75 }),
            "E0 75, E0 F0 75", Hex(bytes));
    }

    private static string Hex(IEnumerable<byte> values) => string.Join(" ", values.Select(static value => value.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>Drain bajtów po starcie/resecie (BAT w buforze) — demo zaczyna od czystego bufora.</summary>
    private static Kbc8042 Drained(Kbc8042 kbc)
    {
        Drain(kbc);
        return kbc;
    }

    private static void Drain(Kbc8042 kbc)
    {
        while (kbc.BufferedOutputCount > 0) kbc.In(0x60);
    }

    /// <summary>Klawiatura odpowiada z opóźnieniem (ACK, kolejne bajty, BAT ~0,5 s), więc czas płynie do pojawienia się bajtu.</summary>
    private static bool HasOutput(Kbc8042 kbc)
    {
        for (var waited = 0; waited <= 4_000_000; waited += 10_000)
        {
            if ((kbc.In(0x64) & 1) != 0) return true;
            kbc.Advance(10_000);
        }
        return false;
    }

    private static byte Read(Kbc8042 kbc)
    {
        HasOutput(kbc);
        return kbc.In(0x60);
    }

    /// <summary>Program 8088 zasemblowany ręcznie (sprawdzony objdump -m i8086); adresy w segmencie 0000.</summary>
    private static class Isr
    {
        public const ushort Main = 0x1000, Handler = 0x1100;
        public const ushort Count = 0x0612, Ring = 0x0700; // licznik INT 9 i bufor 16 bajtów

        public static Pc8088Rig Build(bool translate, bool irq, out Kbc8042 kbc)
        {
            var rig = new Pc8088Rig();
            kbc = new Kbc8042(() => rig.RequestIrq(1));
            rig.Map(0x60, 1, kbc);
            rig.Map(0x64, 1, kbc);
            rig.Load(0, Main, MainProgram);
            rig.Load(0, Handler, HandlerProgram);
            rig.SetVector(0x09, 0, Handler);
            rig.Cpu.JumpFar(0, Main);
            for (var guard = 0; guard < 1000 && !rig.Cpu.InterruptsEnabled; guard++) rig.Run(1);
            rig.Out(0x64, 0x60); // komenda: zapis bajtu konfiguracji
            rig.Out(0x60, (byte)((irq ? 1 : 0) | (translate ? 0x40 : 0)));
            Drain(kbc);
            return rig;
        }

        /// <summary>Inicjalizacja PIC jak BIOS (ICW1 13h, ICW2 08h, ICW4 09h), IMR=FDh (tylko IRQ1), STI, HLT.</summary>
        private static readonly byte[] MainProgram =
        [
            0xFA,                   // 1000 CLI
            0x31, 0xC0,             // 1001 XOR AX,AX
            0x8E, 0xD8,             // 1003 MOV DS,AX
            0x8E, 0xD0,             // 1005 MOV SS,AX
            0xBC, 0x00, 0x0F,       // 1007 MOV SP,0F00h
            0xB0, 0x13, 0xE6, 0x20, // 100A MOV AL,13h / OUT 20h,AL   ICW1
            0xB0, 0x08, 0xE6, 0x21, // 100E MOV AL,08h / OUT 21h,AL   ICW2: wektory 08h–0Fh
            0xB0, 0x09, 0xE6, 0x21, // 1012 MOV AL,09h / OUT 21h,AL   ICW4: 8086, buforowany
            0xB0, 0xFD, 0xE6, 0x21, // 1016 MOV AL,FDh / OUT 21h,AL   IMR: odblokowany tylko IRQ1
            0xFB,                   // 101A STI
            0xF4,                   // 101B HLT
            0xEB, 0xFD,             // 101C JMP 101Bh
        ];

        /// <summary>INT 9: PUSH AX/BX; IN AL,60h; BX = licznik & 0Fh; [0700h+BX] = AL; licznik++; EOI; POP; IRET.</summary>
        private static readonly byte[] HandlerProgram =
        [
            0x50,                   // 1100 PUSH AX
            0x53,                   // 1101 PUSH BX
            0xE4, 0x60,             // 1102 IN AL,60h
            0x8B, 0x1E, 0x12, 0x06, // 1104 MOV BX,[0612h]
            0x83, 0xE3, 0x0F,       // 1108 AND BX,0Fh
            0x88, 0x87, 0x00, 0x07, // 110B MOV [BX+0700h],AL
            0xFF, 0x06, 0x12, 0x06, // 110F INC WORD [0612h]
            0xB0, 0x20,             // 1113 MOV AL,20h
            0xE6, 0x20,             // 1115 OUT 20h,AL               EOI
            0x5B,                   // 1117 POP BX
            0x58,                   // 1118 POP AX
            0xCF,                   // 1119 IRET
        ];
    }
}
