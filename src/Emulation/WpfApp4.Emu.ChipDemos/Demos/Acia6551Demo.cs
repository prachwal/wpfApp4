using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// MOS 6551 ACIA na prawdziwej klasie <see cref="Mos6551"/>: rejestry DATA/STATUS/COMMAND/CONTROL, generator baudów z CONTROL, ramka 5–8 bitów
/// z parzystością, przerwania RX/TX, przepełnienie, echo, linie DCD/DSR/CTS i programowy reset. Czas znaku = zegar·bity/baud (zaokrąglony w górę).
/// Układ używa Plus/4, SuperPET i SwiftLink; demo podłącza go przez wtyczkę pętli zwrotnej albo przez „drugą stronę kabla”.
/// </summary>
public sealed class Acia6551Demo : ChipDemo
{
    private const int Clock = 1_000_000;
    private const byte StatusIrq = 0x80, StatusDsrOff = 0x40, StatusDcdOff = 0x20, StatusTdre = 0x10, StatusRdrf = 0x08, StatusOverrun = 0x04, StatusFraming = 0x02, StatusParity = 0x01;
    private static readonly int[] Bauds = [0, 50, 75, 110, 135, 150, 300, 600, 1200, 1800, 2400, 3600, 4800, 7200, 9600, 19200];

    private Rig _rig = new();
    private byte _previousStatus;
    private string _lastRx = "";

    public override string Id => "mos6551";
    public override string Chip => "ACIA 6551";
    public override string Group => "Commodore";
    public override string Title => "MOS 6551 ACIA — rejestry, baudy i przerwania";
    public override string Description => "Układ szeregowy 6551 (Plus/4, SuperPET, SwiftLink): CONTROL wybiera baud i długość słowa, COMMAND — parzystość, echo i przerwania. Skrypt sprawdza czas znaku, flagi STATUS (TDRE, RDRF, OVRN, PE), IRQ, linie DCD/DSR/CTS i programowy reset.";
    public override long ClockHz => Clock;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("baud", "Prędkość (CONTROL bity 0–3)", DemoParameterKind.Choice, 14, 1, 15, Choices: Enumerable.Range(1, 15).Select(static i => new DemoChoice(i, $"{Bauds[i]} bodów")).ToArray()),
        new("bits", "Bity danych (CONTROL bity 5–6)", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "8"), new(1, "7"), new(2, "6"), new(3, "5")]),
        new("stop", "Bity stopu (CONTROL bit 7)", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "1"), new(1, "2")]),
        new("parity", "Parzystość (COMMAND bity 5–7)", DemoParameterKind.Choice, 0, 0, 4, Choices: [new(0, "brak"), new(1, "nieparzysta"), new(2, "parzysta"), new(3, "mark"), new(4, "space")]),
        new("echo", "Echo (COMMAND bit 4)", DemoParameterKind.Toggle, 0),
        new("rxirq", "Przerwanie RX (COMMAND bit 1 = 0)", DemoParameterKind.Toggle, 0),
        new("loopback", "Wtyczka pętli zwrotnej (WirePlug)", DemoParameterKind.Toggle, 1),
        new("data", "Bajt", DemoParameterKind.Number, 0x41, 0, 255),
        new("send", "CPU: zapis DATA", DemoParameterKind.Action, 0),
        new("far", "Druga strona kabla: wyślij bajt", DemoParameterKind.Action, 0),
        new("read", "CPU: odczyt DATA", DemoParameterKind.Action, 0),
        new("status", "CPU: odczyt STATUS (kasuje IRQ)", DemoParameterKind.Action, 0),
        new("reset", "Programowy reset (zapis STATUS)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("loopback", "Pętla zwrotna i czas znaku", "Zapis DATA: TDRE gaśnie, bajt przechodzi do rejestru przesuwnego, po czasie znaku wraca przez WirePlug i po drugim czasie znaku ustawia RDRF.",
            ParameterKeys: ["baud", "bits", "stop", "parity", "loopback", "data", "send", "read"]),
        new("interrupts", "Przerwania RX i TX", "RDRF z włączonym przerwaniem RX podnosi IRQ i bit 7 STATUS; odczyt STATUS kasuje IRQ; przerwanie TX pojawia się, gdy nadajnik jest wolny.",
            ParameterKeys: ["rxirq", "send", "far", "status"]),
        new("errors", "Przepełnienie i błąd parzystości", "Drugi znak przy pełnym RDRF ustawia OVRN i nie nadpisuje danych; nadajnik z inną parzystością daje PE; odczyt DATA kasuje flagi.",
            ParameterKeys: ["baud", "parity", "data", "far", "read"]),
        new("config", "CONTROL, COMMAND, reset, echo i linie", "Dekodowanie baudów i długości słowa, parzystość z COMMAND, brak zegara wewnętrznego, programowy i sprzętowy reset, echo odebranego znaku, CTS blokuje nadajnik, DCD/DSR zmieniają STATUS.",
            ParameterKeys: ["baud", "bits", "stop", "parity", "echo", "reset"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _rig.Endpoint.OutputByte += value => Record("TxD", $"na wyjściu {value:X2}");
        _previousStatus = _rig.Acia.Peek(1);
        _lastRx = "";
        Configure();
    }

    protected override void OnStep(long cycles)
    {
        for (var remaining = cycles; remaining > 0;)
        {
            var chunk = Math.Min(remaining, 64);
            _rig.Acia.Advance(chunk);
            remaining -= chunk;
        }

        var status = _rig.Acia.Peek(1);
        var changed = (byte)(status ^ _previousStatus);
        if ((changed & StatusRdrf & status) != 0) Record("STATUS", "RDRF: odebrano znak");
        if ((changed & StatusOverrun & status) != 0) Record("STATUS", "OVRN: przepełnienie");
        if ((changed & StatusParity & status) != 0) Record("STATUS", "PE: błąd parzystości");
        if ((changed & StatusIrq & status) != 0) Record("IRQ", "linia IRQ aktywna");
        _previousStatus = status;
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "baud" or "bits" or "stop" or "parity" or "echo" or "rxirq" or "loopback":
                Configure();
                break;
            case "send" when value != 0:
                _rig.Acia.Write(0, (byte)(int)Values["data"]);
                Record("DATA", $"CPU zapisał {(int)Values["data"]:X2}");
                break;
            case "far" when value != 0:
                Record("kabel", _rig.Acia.TrySendToComputer((byte)(int)Values["data"]) ? $"drugi koniec wysyła {(int)Values["data"]:X2}" : "kolejka pełna");
                break;
            case "read" when value != 0:
                var received = _rig.Acia.Read(0);
                _lastRx = $"{received:X2}";
                Record("DATA", $"CPU odczytał {received:X2}");
                break;
            case "status" when value != 0:
                Record("STATUS", $"CPU odczytał {_rig.Acia.Read(1):X2}");
                break;
            case "reset" when value != 0:
                _rig.Acia.Write(1, 0);
                Record("STATUS", "zapis = programowy reset (COMMAND bity 4–0 → 00010, OVRN wyczyszczone)");
                break;
        }
    }

    private void Configure()
    {
        var values = Values;
        var parity = (int)values["parity"] switch { 1 => 0x20, 2 => 0x60, 3 => 0xA0, 4 => 0xE0, _ => 0 };
        var command = 0x01 | ((int)values["rxirq"] != 0 ? 0 : 0x02) | ((int)values["echo"] != 0 ? 0x10 : 0) | parity;
        var control = 0x10 | (int)values["baud"] | ((int)values["bits"] << 5) | ((int)values["stop"] != 0 ? 0x80 : 0);
        _rig.Acia.WirePlug = values["loopback"] != 0;
        _rig.Acia.Write(3, (byte)control);
        _rig.Acia.Write(2, (byte)command);
        if (_rig.Acia.ChipSettings is { } settings) _rig.Acia.FarSettings = settings;
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "loopback" => LoopbackChecks(cancellationToken),
        "interrupts" => InterruptChecks(cancellationToken),
        "errors" => ErrorChecks(cancellationToken),
        "config" => ConfigChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> LoopbackChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Acia.WirePlug = true;
        rig.Configure(control: 0x1E, command: 0x03); // 9600 8N1, zegar wewnętrzny; DTR, bez przerwań
        var idle = rig.Acia.Peek(1);
        yield return DemoCheck.True("STATUS po konfiguracji: TDRE = 1, DCD/DSR nieaktywne (bity 5, 6 = 1) → 70", idle == 0x70, "70", $"{idle:X2}");

        rig.Acia.Write(0, 0x41);
        var afterWrite = rig.Acia.Peek(1);
        var loadCycle = rig.RunUntil(() => (rig.Acia.Peek(1) & StatusTdre) != 0, 100);
        yield return DemoCheck.True("Zapis DATA: TDRE gaśnie, wraca po przejściu bajtu do rejestru przesuwnego", (afterWrite & StatusTdre) == 0 && loadCycle > 0, "TDRE 0 → 1", $"{afterWrite:X2} → po {loadCycle} cyklach");

        var frame = (int)Math.Ceiling(Clock * 10.0 / 9600);
        var txCycle = rig.RunUntil(() => rig.FarBytes.Count > 0, 5_000);
        yield return DemoCheck.True($"Czas znaku 8N1 przy 9600 = ⌈{Clock}·10/9600⌉ = {frame} cykli (nadawanie)", txCycle == frame && rig.FarBytes.SequenceEqual([(byte)0x41]), $"{frame} cykli, 41", $"{txCycle} cykli, {string.Join(",", rig.FarBytes.Select(static b => $"{b:X2}"))}");
        yield return DemoCheck.True("Bajt trafia też do punktu hosta (SendOutput)", rig.HostBytes.SequenceEqual([(byte)0x41]), "41", string.Join(",", rig.HostBytes.Select(static b => $"{b:X2}")));

        var rxCycle = rig.RunUntil(() => (rig.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        yield return DemoCheck.True($"Pętla zwrotna: po kolejnych {frame} cyklach RDRF = 1 (odbiór)", rxCycle == frame, $"{frame}", $"{rxCycle}");

        cancellationToken.ThrowIfCancellationRequested();
        var data = rig.Acia.Read(0);
        yield return DemoCheck.True("Odczyt DATA = 41, RDRF kasowane", data == 0x41 && (rig.Acia.Peek(1) & StatusRdrf) == 0, "41, RDRF 0", $"{data:X2}, STATUS {rig.Acia.Peek(1):X2}");
    }

    private static IEnumerable<DemoCheck> InterruptChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rx = new Rig();
        rx.Configure(control: 0x1E, command: 0x01); // DTR, przerwanie RX włączone (bit 1 = 0)
        rx.Acia.TrySendToComputer(0x5A);
        rx.RunUntil(() => (rx.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        var statusPeek = rx.Acia.Peek(1);
        yield return DemoCheck.True("RDRF z przerwaniem RX: IRQ aktywne i STATUS bit 7 = 1", rx.Acia.Irq && (statusPeek & StatusIrq) != 0, "IRQ, bit 7", $"IRQ {rx.Acia.Irq}, {statusPeek:X2}");
        var statusRead = rx.Acia.Read(1);
        yield return DemoCheck.True("Odczyt STATUS zwraca bit 7 i kasuje IRQ", (statusRead & StatusIrq) != 0 && !rx.Acia.Irq, "bit 7, IRQ 0", $"{statusRead:X2}, IRQ {rx.Acia.Irq}");

        cancellationToken.ThrowIfCancellationRequested();
        var silent = new Rig();
        silent.Configure(control: 0x1E, command: 0x03); // przerwanie RX wyłączone
        silent.Acia.TrySendToComputer(0x5A);
        silent.RunUntil(() => (silent.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        yield return DemoCheck.True("Przy wyłączonym przerwaniu RX flaga RDRF jest, ale IRQ nie", !silent.Acia.Irq, "IRQ 0", $"IRQ {silent.Acia.Irq}");

        cancellationToken.ThrowIfCancellationRequested();
        var tx = new Rig();
        tx.Configure(control: 0x1E, command: 0x05); // DTR, przerwanie TX włączone (bity 3–2 = 01)
        var immediate = tx.Acia.Irq;
        tx.Acia.Read(1);
        var cleared = !tx.Acia.Irq;
        var again = tx.RunUntil(() => tx.Acia.Irq, 5_000);
        yield return DemoCheck.True("Przerwanie TX: od razu przy wolnym nadajniku, po odczycie STATUS gaśnie i wraca co czas znaku", immediate && cleared && again == (int)Math.Ceiling(Clock * 10.0 / 9600), "IRQ, 0, 1042 cykle", $"{immediate}, {cleared}, {again} cykli");

        cancellationToken.ThrowIfCancellationRequested();
        var noClock = new Rig();
        noClock.Configure(control: 0x10, command: 0x05); // baud = 0: brak zegara wewnętrznego
        yield return DemoCheck.True("Bez zegara wewnętrznego (baud 0) przerwanie TX się nie zgłasza", !noClock.Acia.Irq, "IRQ 0", $"IRQ {noClock.Acia.Irq}");
    }

    private static IEnumerable<DemoCheck> ErrorChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Configure(control: 0x1E, command: 0x03);
        rig.Acia.TrySendToComputer(0x11);
        rig.RunUntil(() => (rig.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        rig.Acia.TrySendToComputer(0x22);
        rig.RunUntil(() => (rig.Acia.Peek(1) & StatusOverrun) != 0, 5_000);
        var status = rig.Acia.Peek(1);
        yield return DemoCheck.True("Drugi znak przy pełnym RDRF: OVRN (bit 2) = 1", (status & StatusOverrun) != 0 && (status & StatusRdrf) != 0, "RDRF + OVRN", $"{status:X2}");
        var first = rig.Acia.Read(0);
        yield return DemoCheck.True("Stare dane zachowane (11), odczyt DATA kasuje RDRF i OVRN", first == 0x11 && (rig.Acia.Peek(1) & (StatusRdrf | StatusOverrun)) == 0, "11, flagi 0", $"{first:X2}, STATUS {rig.Acia.Peek(1):X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var parity = new Rig();
        parity.Configure(control: 0x3E, command: 0x63); // 7 bitów, parzystość parzysta
        parity.Acia.FarSettings = new SerialLineSettings(9600, 7, SerialParity.Odd, 1); // nadajnik z nieparzystą
        parity.Acia.TrySendToComputer(0x43); // 3 jedynki: parzystość parzysta wymaga bitu 1, nieparzysta daje 0
        parity.RunUntil(() => (parity.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        var pe = parity.Acia.Peek(1);
        yield return DemoCheck.True("7E1 odbiera znak 7O1: PE (bit 0) = 1, dane 43", (pe & StatusParity) != 0 && parity.Acia.Read(0) == 0x43, "PE, 43", $"{pe:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var matching = new Rig();
        matching.Configure(control: 0x3E, command: 0x63);
        matching.Acia.FarSettings = new SerialLineSettings(9600, 7, SerialParity.Even, 1);
        matching.Acia.TrySendToComputer(0x43);
        matching.RunUntil(() => (matching.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        yield return DemoCheck.True("7E1 odbiera 7E1: bez błędu parzystości", (matching.Acia.Peek(1) & StatusParity) == 0, "PE 0", $"{matching.Acia.Peek(1):X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var mark = new Rig();
        mark.Configure(control: 0x3E, command: 0xA3); // parzystość mark: nadawana, ale nie sprawdzana
        mark.Acia.FarSettings = new SerialLineSettings(9600, 7, SerialParity.Space, 1);
        mark.Acia.TrySendToComputer(0x43);
        mark.RunUntil(() => (mark.Acia.Peek(1) & StatusRdrf) != 0, 5_000);
        yield return DemoCheck.True("Parzystość mark/space nie jest sprawdzana (karta danych): PE = 0", (mark.Acia.Peek(1) & StatusParity) == 0, "PE 0", $"{mark.Acia.Peek(1):X2}");
    }

    private static IEnumerable<DemoCheck> ConfigChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Configure(control: 0x1E, command: 0x03);
        yield return DemoCheck.True("CONTROL 1Eh → 9600 8N1", rig.Acia.ChipSettings == new SerialLineSettings(9600, 8, SerialParity.None, 1), "9600 8N1", rig.Acia.ChipSettings?.ToString() ?? "brak");
        rig.Configure(control: 0xBF, command: 0x03);
        yield return DemoCheck.True("CONTROL BFh → 19200, 7 bitów (bity 5–6 = 01), 2 stopy", rig.Acia.ChipSettings == new SerialLineSettings(19200, 7, SerialParity.None, 2), "19200 7N2", rig.Acia.ChipSettings?.ToString() ?? "brak");
        rig.Configure(control: 0x10, command: 0x03);
        yield return DemoCheck.True("CONTROL z baud 0: brak zegara wewnętrznego (ChipSettings = null)", rig.Acia.ChipSettings is null, "null", rig.Acia.ChipSettings?.ToString() ?? "null");

        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (command, expected) in new[] { (0x21, SerialParity.Odd), (0x61, SerialParity.Even), (0xA1, SerialParity.Mark), (0xE1, SerialParity.Space) })
        {
            rig.Configure(control: 0x1E, command: (byte)command);
            yield return DemoCheck.True($"COMMAND {command:X2}h → parzystość {expected}", rig.Acia.ChipSettings?.Parity == expected, expected.ToString(), rig.Acia.ChipSettings?.Parity.ToString() ?? "brak");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var programmed = new Rig();
        programmed.Configure(control: 0x1E, command: 0xEB);
        programmed.Acia.Write(1, 0);
        yield return DemoCheck.True("Programowy reset (zapis STATUS): COMMAND = (EBh & E0h) | 02h = E2h, CONTROL bez zmian", programmed.Acia.Peek(2) == 0xE2 && programmed.Acia.Peek(3) == 0x1E, "E2, 1E", $"{programmed.Acia.Peek(2):X2}, {programmed.Acia.Peek(3):X2}");
        programmed.Acia.Reset();
        yield return DemoCheck.True("Reset sprzętowy: COMMAND = 02h, CONTROL = 00h", programmed.Acia.Peek(2) == 0x02 && programmed.Acia.Peek(3) == 0, "02, 00", $"{programmed.Acia.Peek(2):X2}, {programmed.Acia.Peek(3):X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var echo = new Rig();
        echo.Configure(control: 0x1E, command: 0x13); // DTR, echo
        echo.Acia.TrySendToComputer(0x5A);
        echo.RunUntil(() => echo.FarBytes.Count > 0, 5_000);
        yield return DemoCheck.True("Echo (COMMAND bit 4): odebrany znak 5A wraca na TxD", echo.FarBytes.SequenceEqual([(byte)0x5A]) && echo.HostBytes.SequenceEqual([(byte)0x5A]), "5A na TxD i w hoście", string.Join(",", echo.FarBytes.Select(static b => $"{b:X2}")));

        cancellationToken.ThrowIfCancellationRequested();
        var lines = new Rig();
        lines.Configure(control: 0x1E, command: 0x01);
        lines.Acia.SetDeviceLines(new SerialDeviceLines(Cts: true, Dsr: true, Dcd: true, Ri: false));
        var asserted = lines.Acia.Peek(1);
        yield return DemoCheck.True("DCD i DSR aktywne: bity 5 i 6 STATUS = 0 (logika ujemna), zmiana wywołuje IRQ przy włączonym RX", (asserted & (StatusDcdOff | StatusDsrOff)) == 0 && lines.Acia.Irq, "bity 5–6 = 0, IRQ", $"{asserted:X2}, IRQ {lines.Acia.Irq}");

        var blocked = new Rig();
        blocked.Configure(control: 0x1E, command: 0x03);
        blocked.Acia.SetDeviceLines(new SerialDeviceLines(Cts: false, Dsr: false, Dcd: false, Ri: false));
        blocked.Acia.Write(0, 0x41);
        blocked.Run(5_000);
        yield return DemoCheck.True("CTS nieaktywne: nadajnik stoi (TDRE = 0, nic nie wychodzi)", (blocked.Acia.Peek(1) & StatusTdre) == 0 && blocked.FarBytes.Count == 0, "TDRE 0, 0 znaków", $"{blocked.Acia.Peek(1):X2}, {blocked.FarBytes.Count} znaków");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var status = _rig.Acia.Peek(1);
        return
        [
            new("DATA", 0, _rig.Acia.Peek(0)),
            new("STATUS", 1, status, StatusText(status)),
            new("COMMAND", 2, _rig.Acia.Peek(2)),
            new("CONTROL", 3, _rig.Acia.Peek(3)),
            new("IRQ", 4, (byte)(_rig.Acia.Irq ? 1 : 0)),
        ];
    }

    private static string StatusText(byte status)
    {
        List<string> flags = [];
        if ((status & StatusIrq) != 0) flags.Add("IRQ");
        if ((status & StatusTdre) != 0) flags.Add("TDRE");
        if ((status & StatusRdrf) != 0) flags.Add("RDRF");
        if ((status & StatusOverrun) != 0) flags.Add("OVRN");
        if ((status & StatusFraming) != 0) flags.Add("FE");
        if ((status & StatusParity) != 0) flags.Add("PE");
        return $"{status:X2} {string.Join(' ', flags)}".TrimEnd();
    }

    protected override string? ReadText() => $"{_rig.Acia.ChipSettings?.Baud.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "zegar zewnętrzny"} {_rig.Acia.ChipSettings?.Format}; ostatnio odczytano: {(_lastRx.Length == 0 ? "—" : _lastRx)}";

    private sealed class Rig
    {
        public Rig()
        {
            Acia = new Mos6551(Endpoint, Clock);
            Acia.FarReceived += value => FarBytes.Add(value.Value);
            Endpoint.OutputByte += value => HostBytes.Add(value);
        }

        public SerialHostEndpoint Endpoint { get; } = new();
        public Mos6551 Acia { get; }
        public List<byte> FarBytes { get; } = [];
        public List<byte> HostBytes { get; } = [];

        public void Configure(byte control, byte command)
        {
            Acia.Write(3, control);
            Acia.Write(2, command);
            if (Acia.ChipSettings is { } settings) Acia.FarSettings = settings; // druga strona kabla nadaje tak, jak układ oczekuje
        }

        public void Run(int cycles)
        {
            for (var i = 0; i < cycles; i++) Acia.Advance(1);
        }

        /// <summary>Liczba cykli (po jednym) do spełnienia warunku; −1, gdy nie nastąpił w <paramref name="limit"/>.</summary>
        public int RunUntil(Func<bool> condition, int limit)
        {
            for (var cycle = 1; cycle <= limit; cycle++)
            {
                Acia.Advance(1);
                if (condition()) return cycle;
            }

            return -1;
        }
    }
}
