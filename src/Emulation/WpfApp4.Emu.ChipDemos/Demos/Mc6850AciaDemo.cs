using System.Globalization;
using WpfApp4.Emu.Machines.AtariSt;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// MC6850 ACIA z Atari ST (klawiatura IKBD i MIDI) na prawdziwej klasie <see cref="Mc6850Acia"/>. Model jest uproszczony i demo to pokazuje:
/// jest rejestr STATUS (RDRF, TDRE, IRQ), rejestr sterujący z master resetem (CR1:CR0 = 11), kolejka odbiorcza zamiast jednego bufora i zapis TDR
/// przekazany od razu na wyjście. Nie ma zegara, dzielników /1 /16 /64, kontroli ramki, parzystości ani flag OVRN, FE, PE, więc te pola CR demo tylko
/// dekoduje, a sprawdzenia mówią wprost, czego klasa nie robi.
/// </summary>
public sealed class Mc6850AciaDemo : ChipDemo
{
    private const int Capacity = 8;
    private static readonly string[] Dividers = ["/1", "/16", "/64", "master reset"];
    private static readonly string[] Formats = ["7E2", "7O2", "7E1", "7O1", "8N2", "8N1", "8E1", "8O1"];

    private Rig _rig = new(Capacity);
    private string _lastRead = "";

    public override string Id => "atarist.mc6850";
    public override string Chip => "MC6850 ACIA";
    public override string Group => "Atari ST";
    public override string Title => "MC6850 ACIA — STATUS, kolejka odbiorcza i master reset";
    public override string Description => "Układ szeregowy 6850 z Atari ST (IKBD i MIDI). Skrypt sprawdza flagi STATUS (TDRE, RDRF, IRQ), master reset, pętlę zwrotną nadajnika na odbiornik i kolejkę odbiorczą. Dzielniki zegara, długość słowa i parzystość są tylko zapisem w CR; emulator ich nie modeluje, więc OVRN, FE i PE nie powstają.";
    public override long ClockHz => 500_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("divider", "Dzielnik zegara (CR bity 0–1)", DemoParameterKind.Choice, 1, 0, 2, Choices: [new(0, "/1"), new(1, "/16"), new(2, "/64")]),
        new("format", "Format słowa (CR bity 2–4)", DemoParameterKind.Choice, 5, 0, 7, Choices: Formats.Select(static (f, i) => new DemoChoice(i, f)).ToArray()),
        new("rxirq", "Przerwanie RX (CR bit 7)", DemoParameterKind.Toggle, 0),
        new("loopback", "Pętla zwrotna (TxD → RxD)", DemoParameterKind.Toggle, 1),
        new("data", "Bajt", DemoParameterKind.Number, 0x41, 0, 255),
        new("send", "CPU: zapis TDR", DemoParameterKind.Action, 0),
        new("far", "Druga strona: wyślij bajt", DemoParameterKind.Action, 0),
        new("read", "CPU: odczyt RDR", DemoParameterKind.Action, 0),
        new("status", "CPU: odczyt SR", DemoParameterKind.Action, 0),
        new("reset", "Master reset (CR = 03)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("reset", "Master reset i flagi", "Po resecie STATUS = TDRE; master reset czyści CR, kolejkę i IRQ nawet przy innych bitach w słowie.",
            ParameterKeys: ["rxirq", "far", "reset", "status"]),
        new("loopback", "Pętla zwrotna i przerwanie RX", "Zapis TDR trafia na wyjście i przez pętlę do odbiornika: RDRF, z włączonym RIE także IRQ i bit 7 STATUS; odczyt RDR kasuje obie flagi.",
            ParameterKeys: ["rxirq", "loopback", "data", "send", "read"]),
        new("fifo", "Kolejka odbiorcza", $"Kolejka mieści {Capacity} bajtów w kolejności nadejścia; dziewiąty jest odrzucany bez zmiany kolejki; odczyt z pustej kolejki powtarza ostatni bajt bez RDRF.",
            ParameterKeys: ["data", "far", "read"]),
        new("control", "Rejestr sterujący", "Zapis CR przechowuje dzielnik, format słowa, sterowanie nadajnikiem i RIE; dekodowanie pól zgadza się z kartą katalogową. Sprawdzenia mówią też, czego model nie robi.",
            ParameterKeys: ["divider", "format", "rxirq", "reset"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig(Capacity);
        _rig.Acia.Reset();
        _lastRead = "";
        Configure();
    }

    protected override void OnStep(long cycles) { /* MC6850 w emulatorze nie ma zegara: stan zmienia się tylko zapisem i odczytem */ }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "divider" or "format" or "rxirq":
                Configure();
                break;
            case "loopback":
                _rig.Loopback = value != 0;
                break;
            case "send" when value != 0:
                _rig.Acia.Write(1, (byte)(int)Values["data"]);
                Record("TDR", $"CPU zapisał {(int)Values["data"]:X2}");
                break;
            case "far" when value != 0:
                Record("RxD", _rig.Acia.TryEnqueue((byte)(int)Values["data"]) ? $"druga strona wysyła {(int)Values["data"]:X2}" : "kolejka pełna, bajt odrzucony");
                break;
            case "read" when value != 0:
                var received = _rig.Acia.Read(1);
                _lastRead = $"{received:X2}";
                Record("RDR", $"CPU odczytał {received:X2}");
                break;
            case "status" when value != 0:
                Record("SR", $"CPU odczytał {_rig.Acia.Read(0):X2}");
                break;
            case "reset" when value != 0:
                _rig.Acia.Write(0, Mc6850Acia.ControlMasterResetMask);
                Record("CR", "master reset");
                break;
        }
    }

    private void Configure()
    {
        var values = Values;
        _rig.Loopback = values["loopback"] != 0;
        _rig.Acia.Write(0, ControlWord((int)values["divider"], (int)values["format"], 0, values["rxirq"] != 0));
    }

    private static byte ControlWord(int divider, int format, int txControl, bool rxIrq) => (byte)(divider | (format << 2) | (txControl << 5) | (rxIrq ? Mc6850Acia.ControlRxIrqEnable : 0));

    private static string StatusText(byte status) => string.Join(' ', new[] { (status & Mc6850Acia.StatusRdrf) != 0 ? "RDRF" : null, (status & Mc6850Acia.StatusTdre) != 0 ? "TDRE" : null, (status & Mc6850Acia.StatusIrq) != 0 ? "IRQ" : null }.OfType<string>());

    private static string ControlText(byte control)
    {
        var divider = Dividers[control & 3];
        return $"{divider}, {Formats[(control >> 2) & 7]}, TX {(control >> 5) & 3}, RIE {((control & Mc6850Acia.ControlRxIrqEnable) != 0 ? "tak" : "nie")}";
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "reset" => ResetChecks(),
        "loopback" => LoopbackChecks(),
        "fifo" => FifoChecks(),
        "control" => ControlChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> ResetChecks()
    {
        var rig = new Rig(Capacity);
        yield return DemoCheck.Equal("STATUS po włączeniu = TDRE", (byte)Mc6850Acia.StatusTdre, rig.Acia.Status);
        rig.Acia.Write(0, ControlWord(1, 5, 0, rxIrq: true));
        rig.Acia.Enqueue(0x11);
        rig.Acia.Enqueue(0x22);
        yield return DemoCheck.Equal("RDRF, IRQ i TDRE przy danych i RIE", (byte)(Mc6850Acia.StatusRdrf | Mc6850Acia.StatusTdre | Mc6850Acia.StatusIrq), rig.Acia.Status);
        rig.Acia.Write(0, (byte)(0x90 | Mc6850Acia.ControlMasterResetMask));
        yield return DemoCheck.Equal("Master reset (CR1:CR0 = 11) czyści CR mimo innych bitów", (byte)0, rig.Acia.Control);
        yield return DemoCheck.Equal("Master reset opróżnia kolejkę odbiorczą", 0, rig.Acia.ReceiveCount);
        yield return DemoCheck.Equal("Po resecie STATUS = TDRE (bez RDRF i IRQ)", (byte)Mc6850Acia.StatusTdre, rig.Acia.Status);
        rig.Acia.Write(0, (byte)Mc6850Acia.ControlRxIrqEnable);
        yield return DemoCheck.True("Po resecie można znów ustawić RIE", rig.Acia.RxIrqEnabled && !rig.Acia.IrqActive, "RIE=1, IRQ=0", $"RIE={rig.Acia.RxIrqEnabled}, IRQ={rig.Acia.IrqActive}");
    }

    private static IEnumerable<DemoCheck> LoopbackChecks()
    {
        var rig = new Rig(Capacity) { Loopback = true };
        rig.Acia.Write(0, ControlWord(1, 5, 0, rxIrq: true));
        rig.Acia.Write(1, 0x5A);
        yield return DemoCheck.Equal("Zapis TDR trafia na wyjście", "5A", string.Join(' ', rig.Transmitted.Select(static b => $"{b:X2}")));
        yield return DemoCheck.Equal("Pętla: bajt wrócił do odbiornika", 1, rig.Acia.ReceiveCount);
        yield return DemoCheck.Equal("STATUS: RDRF + TDRE + IRQ", (byte)(Mc6850Acia.StatusRdrf | Mc6850Acia.StatusTdre | Mc6850Acia.StatusIrq), rig.Acia.Status);
        yield return DemoCheck.True("Odczyt SR nie kasuje IRQ (kasuje go dopiero odczyt RDR)", rig.Acia.Read(0) == rig.Acia.Status && rig.Acia.IrqActive, "IRQ nadal aktywne", $"IRQ={rig.Acia.IrqActive}");
        yield return DemoCheck.Equal("Odczyt RDR zwraca wysłany bajt", (byte)0x5A, rig.Acia.Read(1));
        yield return DemoCheck.Equal("Po odczycie RDR: RDRF i IRQ zgaszone", (byte)Mc6850Acia.StatusTdre, rig.Acia.Status);

        var open = new Rig(Capacity) { Loopback = false };
        open.Acia.Write(1, 0x77);
        yield return DemoCheck.True("Bez pętli bajt nie wraca, RDRF = 0", open.Transmitted.SequenceEqual(new byte[] { 0x77 }) && !open.Acia.HasReceiveData, "TxD=77, kolejka pusta", $"kolejka={open.Acia.ReceiveCount}");

        var noIrq = new Rig(Capacity);
        noIrq.Acia.Enqueue(0x01);
        yield return DemoCheck.True("RDRF bez RIE nie podnosi IRQ", (noIrq.Acia.Status & Mc6850Acia.StatusRdrf) != 0 && !noIrq.Acia.IrqActive, "RDRF=1, IRQ=0", StatusText(noIrq.Acia.Status));
    }

    private static IEnumerable<DemoCheck> FifoChecks()
    {
        var rig = new Rig(Capacity);
        for (var i = 0; i < Capacity; i++) rig.Acia.Enqueue((byte)(0x10 + i));
        yield return DemoCheck.Equal("Kolejka przyjęła pełną pojemność", Capacity, rig.Acia.ReceiveCount);
        yield return DemoCheck.True("Bajt ponad pojemność jest odrzucony", !rig.Acia.TryEnqueue(0xEE) && rig.Acia.ReceiveCount == Capacity, "false, licznik bez zmian", $"licznik={rig.Acia.ReceiveCount}");
        var order = Enumerable.Range(0, Capacity).Select(_ => rig.Acia.Read(1)).ToArray();
        yield return DemoCheck.Equal("Kolejność FIFO i brak bajtu 0xEE", string.Join(' ', Enumerable.Range(0, Capacity).Select(static i => $"{0x10 + i:X2}")), string.Join(' ', order.Select(static b => $"{b:X2}")));
        yield return DemoCheck.Equal("Po opróżnieniu RDRF = 0", (byte)Mc6850Acia.StatusTdre, rig.Acia.Status);
        yield return DemoCheck.Equal("Odczyt z pustej kolejki powtarza ostatni bajt", order[^1], rig.Acia.Read(1));

        var span = new Rig(Capacity);
        for (var i = 0; i < Capacity - 2; i++) span.Acia.Enqueue(1);
        yield return DemoCheck.True("Zapis bloku 3 bajtów przy 2 wolnych miejscach jest odrzucony w całości", !span.Acia.TryEnqueue([1, 2, 3]) && span.Acia.ReceiveCount == Capacity - 2, "false, bez zmian", $"licznik={span.Acia.ReceiveCount}");
    }

    private static IEnumerable<DemoCheck> ControlChecks()
    {
        var rig = new Rig(Capacity);
        var allMatch = true;
        string? firstBad = null;
        for (var divider = 0; divider < 3; divider++)
        for (var format = 0; format < 8; format++)
        for (var tx = 0; tx < 4; tx++)
        {
            var word = ControlWord(divider, format, tx, rxIrq: false);
            rig.Acia.Write(0, word);
            var decoded = (rig.Acia.Control & 3, (rig.Acia.Control >> 2) & 7, (rig.Acia.Control >> 5) & 3);
            if (decoded != (divider, format, tx) && allMatch) { allMatch = false; firstBad = $"{word:X2}"; }
        }
        yield return DemoCheck.True("CR przechowuje dzielnik, format i sterowanie TX (3·8·4 słów)", allMatch, "wszystkie pola odczytane bez zmian", firstBad ?? "zgodne");

        rig.Acia.Write(0, ControlWord(2, 6, 1, rxIrq: true));
        yield return DemoCheck.Equal("Dekodowanie CR: /64, 8E1, TX 1, RIE", "/64, 8E1, TX 1, RIE tak", ControlText(rig.Acia.Control));
        yield return DemoCheck.True("RIE to bit 7 CR", rig.Acia.RxIrqEnabled, "RIE=1", $"RIE={rig.Acia.RxIrqEnabled}");

        rig.Acia.Write(1, 0x00);
        yield return DemoCheck.Equal("Model ST: nadajnik natychmiastowy, TDRE = 1 zaraz po zapisie TDR", (byte)Mc6850Acia.StatusTdre, (byte)(rig.Acia.Status & Mc6850Acia.StatusTdre));
        yield return DemoCheck.True("Model ST: brak flag OVRN, FE, PE (bity 2–4 STATUS zawsze 0)", (rig.Acia.Status & 0x1C) == 0, "bity 2–4 = 0", $"STATUS={rig.Acia.Status:X2}");

        var slow = new Rig(Capacity);
        slow.Acia.Write(0, ControlWord(2, 5, 0, rxIrq: false));
        slow.Acia.Enqueue(0x42);
        yield return DemoCheck.True("Model ST: dzielnik /64 nie opóźnia odbioru (RDRF od razu)", slow.Acia.HasReceiveData, "RDRF bez czekania na czas znaku", StatusText(slow.Acia.Status));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var acia = _rig.Acia;
        return
        [
            new("STATUS", 0, acia.Status, StatusText(acia.Status)),
            new("RDR", 1, acia.ReceiveData),
            new("CR", 2, acia.Control, ControlText(acia.Control)),
            new("TDR", 3, acia.LastTransmitted),
            new("FIFO", 4, (byte)acia.ReceiveCount, $"{acia.ReceiveCount}/{acia.ReceiveCapacity}"),
            new("IRQ", 5, (byte)(acia.IrqActive ? 1 : 0)),
        ];
    }

    protected override string? ReadText() => $"{ControlText(_rig.Acia.Control)}; ostatnio odczytano: {(_lastRead.Length == 0 ? "—" : _lastRead)}; wysłano {_rig.Transmitted.Count.ToString(CultureInfo.InvariantCulture)} bajtów";

    private sealed class Rig
    {
        public Rig(int capacity) => Acia = new Mc6850Acia(capacity, onTransmit: value => { Transmitted.Add(value); if (Loopback) Acia!.TryEnqueue(value); });

        public Mc6850Acia Acia { get; }
        public List<byte> Transmitted { get; } = [];
        public bool Loopback { get; set; }
    }
}
