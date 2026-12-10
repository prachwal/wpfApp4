using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Dwa prawdziwe <see cref="SerialLineUart"/> połączone kablem null-modem (TXD A → RXD B i odwrotnie), taktowane po jednym cyklu zegara maszyny.
/// Pokazuje czas ramki liczony w 1/(2·baud·zegar), próbkowanie w środku bitu, ciągłość zegara bitów między kolejnymi ramkami,
/// parzystość i fałszywy start przy złym baudzie. Układ nie ma sprzętowej kontroli przepływu — RTS/CTS obsługuje strona maszyny (np. HonorRts w porcie).
/// </summary>
public sealed class SerialLineUartDemo : ChipDemo
{
    private const long Clock = 1_000_000;
    private Rig _rig = new();
    private string _last = "";

    public override string Id => "serial.uart";
    public override string Chip => "SerialLineUart";
    public override string Group => "Wieloplatformowe";
    public override string Title => "Kabel szeregowy — dwa UART-y";
    public override string Description => "Para SerialLineUart na wspólnym kablu: ramka start + dane + parzystość + stop, czas z ustawień baud/format, odbiór próbkowany w środku bitu. Parametry zmieniają baud i format każdej strony, więc widać błąd parzystości i odrzucony fałszywy start.";
    public override long ClockHz => Clock;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("baudA", "Baud A", DemoParameterKind.Choice, 9600, 1200, 19200, Choices: Bauds.Select(static b => new DemoChoice(b, $"{b}")).ToArray()),
        new("baudB", "Baud B", DemoParameterKind.Choice, 9600, 1200, 19200, Choices: Bauds.Select(static b => new DemoChoice(b, $"{b}")).ToArray()),
        new("parityA", "Parzystość A", DemoParameterKind.Choice, 0, 0, 2, Choices: [new(0, "brak"), new(1, "nieparzysta"), new(2, "parzysta")]),
        new("parityB", "Parzystość B", DemoParameterKind.Choice, 0, 0, 2, Choices: [new(0, "brak"), new(1, "nieparzysta"), new(2, "parzysta")]),
        new("data", "Bajt", DemoParameterKind.Number, 0x55, 0, 127),
        new("sendA", "A wysyła", DemoParameterKind.Action, 0),
        new("sendB", "B wysyła", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("frame-timing", "Czas ramki 8N1", "Ramka 10 bitów, start natychmiast niski, odbiornik zgłasza bajt po 9,5 bita (środek bitu stopu), czyli (2·9+1)·zegar/(2·baud) cykli.",
            ParameterKeys: ["baudA", "baudB", "data", "sendA"]),
        new("back-to-back", "Ramki jedna za drugą", "Druga ramka startuje z nadwyżką czasu po pierwszej, więc odstęp odbiorów to dokładnie czas ramki, bez dryfu; kierunek B → A działa tak samo.",
            ParameterKeys: ["baudA", "data", "sendA", "sendB"]),
        new("parity", "Parzystość i niezgodne formaty", "Zgodne formaty 7E1 przechodzą czysto; nadajnik nieparzysty wobec odbiornika parzystego daje ParityError; inny baud odbiornika odrzuca ramkę jako fałszywy start.",
            ParameterKeys: ["baudA", "baudB", "parityA", "parityB", "data", "sendA"]),
    ];

    private static readonly int[] Bauds = [1200, 2400, 4800, 9600, 19200];

    protected override void OnReset()
    {
        _rig = new Rig();
        _rig.A.Received += value => Note("A", value);
        _rig.B.Received += value => Note("B", value);
        _last = "";
        Apply();
    }

    private void Note(string side, SerialByte value)
    {
        _last = $"{side} odebrał {value.Value:X2}{(value.ParityError ? " PE" : "")}{(value.FramingError ? " FE" : "")}";
        Record($"UART {side}", _last);
    }

    protected override void OnStep(long cycles) => _rig.Run((int)cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "baudA" or "baudB" or "parityA" or "parityB":
                Apply();
                break;
            case "sendA" when value != 0:
                Record("UART A", _rig.A.TrySend((byte)(int)Values["data"]) ? $"nadaje {(int)Values["data"]:X2}" : "nadajnik zajęty");
                break;
            case "sendB" when value != 0:
                Record("UART B", _rig.B.TrySend((byte)(int)Values["data"]) ? $"nadaje {(int)Values["data"]:X2}" : "nadajnik zajęty");
                break;
        }
    }

    private void Apply()
    {
        var values = Values;
        _rig.A.Settings = Format((int)values["baudA"], (int)values["parityA"]);
        _rig.B.Settings = Format((int)values["baudB"], (int)values["parityB"]);
    }

    private static SerialLineSettings Format(int baud, int parity) => new(baud, 7, parity switch { 1 => SerialParity.Odd, 2 => SerialParity.Even, _ => SerialParity.None }, 1);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "frame-timing" => TimingChecks(cancellationToken),
        "back-to-back" => BackToBackChecks(cancellationToken),
        "parity" => ParityChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> TimingChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        yield return DemoCheck.True("Linia w spoczynku: RXD = mark (1) po obu stronach", rig.A.Rxd && rig.B.Rxd, "1, 1", $"{rig.A.Rxd}, {rig.B.Rxd}");
        rig.A.TrySend(0x55);
        yield return DemoCheck.True("TrySend: bit startu pojawia się od razu (RXD B = 0), nadajnik zajęty", !rig.A.Rxd && rig.A.IsSending && !rig.A.TrySend(0x01), "RXD 0, zajęty, drugi zapis odrzucony", $"RXD {rig.A.Rxd}, zajęty {rig.A.IsSending}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Run(2_000);
        var expected = (int)Math.Ceiling(19.0 * Clock / (2 * 9600));
        yield return DemoCheck.True($"Odbiór 55 po {expected} cyklach = ⌈(2·9+1)·zegar/(2·baud)⌉ (środek bitu stopu 8N1 = 9,5 bita)", rig.ReceivedB.Count == 1 && rig.ReceivedB[0].Tick == expected && rig.ReceivedB[0].Value.Value == 0x55, $"{expected} cykli, 55", rig.ReceivedB.Count == 0 ? "brak" : $"{rig.ReceivedB[0].Tick} cykli, {rig.ReceivedB[0].Value.Value:X2}");
        yield return DemoCheck.True("Bez błędów ramki i parzystości; linia wraca do mark", rig.ReceivedB.Count == 1 && !rig.ReceivedB[0].Value.FramingError && !rig.ReceivedB[0].Value.ParityError && rig.A.Rxd && !rig.A.IsSending, "brak FE/PE, RXD 1", $"RXD {rig.A.Rxd}");
    }

    private static IEnumerable<DemoCheck> BackToBackChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        byte[] message = [0x48, 0x69];
        var next = 0;
        rig.OnTick = () => { if (next < message.Length && !rig.A.IsSending && rig.A.TrySend(message[next])) next++; };
        rig.Run(4_000);
        var gap = rig.ReceivedB.Count == 2 ? rig.ReceivedB[1].Tick - rig.ReceivedB[0].Tick : -1;
        yield return DemoCheck.True("Dwa bajty 48 69 odebrane po kolei", rig.ReceivedB.Select(static r => r.Value.Value).SequenceEqual(message), "48 69", string.Join(" ", rig.ReceivedB.Select(static r => $"{r.Value.Value:X2}")));
        yield return DemoCheck.True("Odstęp odbiorów = czas ramki 1041–1042 cykle (10 bitów przy 9600, bez dryfu)", gap is 1041 or 1042, "1041–1042", $"{gap}");

        cancellationToken.ThrowIfCancellationRequested();
        var reverse = new Rig();
        reverse.B.TrySend(0x3C);
        reverse.Run(2_000);
        yield return DemoCheck.True("Kierunek B → A: bajt 3C odebrany przez A", reverse.ReceivedA.Select(static r => r.Value.Value).SequenceEqual([(byte)0x3C]), "3C", string.Join(" ", reverse.ReceivedA.Select(static r => $"{r.Value.Value:X2}")));

        cancellationToken.ThrowIfCancellationRequested();
        var reset = new Rig();
        reset.A.TrySend(0x11);
        reset.Run(100);
        reset.A.Reset();
        yield return DemoCheck.True("Reset w trakcie ramki: nadajnik wolny, linia mark", !reset.A.IsSending && reset.A.Rxd, "wolny, RXD 1", $"zajęty {reset.A.IsSending}, RXD {reset.A.Rxd}");
    }

    private static IEnumerable<DemoCheck> ParityChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var even = new Rig();
        even.A.Settings = even.B.Settings = new SerialLineSettings(9600, 7, SerialParity.Even, 1);
        even.A.TrySend(0x43);
        even.Run(2_000);
        yield return DemoCheck.True("7E1 ↔ 7E1: bajt 43 bez błędów", even.ReceivedB.Count == 1 && even.ReceivedB[0].Value is { Value: 0x43, ParityError: false, FramingError: false }, "43, bez PE/FE", even.ReceivedB.Count == 0 ? "brak" : even.ReceivedB[0].Value.ToString());

        cancellationToken.ThrowIfCancellationRequested();
        var mismatch = new Rig();
        mismatch.A.Settings = new SerialLineSettings(9600, 7, SerialParity.Odd, 1);
        mismatch.B.Settings = new SerialLineSettings(9600, 7, SerialParity.Even, 1);
        mismatch.A.TrySend(0x43); // 3 jedynki: nieparzysta daje bit 0, parzysta oczekuje 1
        mismatch.Run(2_000);
        yield return DemoCheck.True("7O1 → 7E1: ParityError, dane 43 dochodzą", mismatch.ReceivedB.Count == 1 && mismatch.ReceivedB[0].Value is { Value: 0x43, ParityError: true }, "43, PE", mismatch.ReceivedB.Count == 0 ? "brak" : mismatch.ReceivedB[0].Value.ToString());

        cancellationToken.ThrowIfCancellationRequested();
        var wrongBaud = new Rig();
        wrongBaud.B.Settings = new SerialLineSettings(4800, 7, SerialParity.None, 1);
        wrongBaud.A.Settings = new SerialLineSettings(9600, 7, SerialParity.None, 1);
        wrongBaud.A.TrySend(0x55);
        wrongBaud.Run(3_000);
        yield return DemoCheck.True("Odbiornik 4800 wobec nadajnika 9600: poprawny bajt 55 nie dochodzi (fałszywy start lub błąd ramki)", !wrongBaud.ReceivedB.Any(static r => r.Value is { Value: 0x55, FramingError: false, ParityError: false }), "brak czystego 55", wrongBaud.ReceivedB.Count == 0 ? "nic nie odebrano" : string.Join(" ", wrongBaud.ReceivedB.Select(static r => r.Value.ToString())));

        cancellationToken.ThrowIfCancellationRequested();
        var changeMid = new Rig();
        changeMid.A.TrySend(0x2A);
        changeMid.A.Settings = new SerialLineSettings(2400, 7, SerialParity.Even, 1); // zmiana formatu w trakcie ramki dotyczy dopiero następnej
        changeMid.Run(2_000);
        yield return DemoCheck.True("Zmiana ustawień w trakcie ramki działa od następnej (bieżąca kończy się po starym czasie)", changeMid.ReceivedB.Count == 1 && changeMid.ReceivedB[0].Value.Value == 0x2A && changeMid.ReceivedB[0].Tick == (int)Math.Ceiling(19.0 * Clock / (2 * 9600)), "2A po 990 cyklach", changeMid.ReceivedB.Count == 0 ? "brak" : $"{changeMid.ReceivedB[0].Value.Value:X2} po {changeMid.ReceivedB[0].Tick}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("RXD A", 0, (byte)(_rig.A.Rxd ? 1 : 0), _rig.A.Rxd ? "mark" : "space"),
        new("RXD B", 1, (byte)(_rig.B.Rxd ? 1 : 0), _rig.B.Rxd ? "mark" : "space"),
        new("A nadaje", 2, (byte)(_rig.A.IsSending ? 1 : 0), _rig.A.Settings.Format),
        new("B nadaje", 3, (byte)(_rig.B.IsSending ? 1 : 0), _rig.B.Settings.Format),
    ];

    protected override string? ReadText() => _last.Length == 0 ? null : _last;

    private sealed class Rig
    {
        private int _tick;

        public Rig()
        {
            A = new SerialLineUart(Clock) { Settings = new SerialLineSettings(9600, 8, SerialParity.None, 1) };
            B = new SerialLineUart(Clock) { Settings = new SerialLineSettings(9600, 8, SerialParity.None, 1) };
            A.Received += value => ReceivedA.Add((_tick, value));
            B.Received += value => ReceivedB.Add((_tick, value));
        }

        public SerialLineUart A { get; }
        public SerialLineUart B { get; }
        public List<(int Tick, SerialByte Value)> ReceivedA { get; } = [];
        public List<(int Tick, SerialByte Value)> ReceivedB { get; } = [];
        public Action? OnTick { get; set; }

        /// <summary>Po jednym cyklu zegara (dokumentowane założenie układu: poziom stały w czasie jednego Advance); kabel krzyżowy TXD↔RXD.</summary>
        public void Run(int cycles)
        {
            for (var i = 0; i < cycles; i++)
            {
                _tick++;
                OnTick?.Invoke();
                A.Advance(1, B.Rxd);
                B.Advance(1, A.Rxd);
            }
        }
    }
}
