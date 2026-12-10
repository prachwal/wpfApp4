using System.Globalization;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// MFP 68901 z Atari ST (i X68000) na prawdziwej klasie <see cref="Mfp68901"/>. Układ ma 16 kanałów przerwań: kanały 15..8 leżą w rejestrach A
/// (IERA, IPRA, ISRA, IMRA), kanały 7..0 w rejestrach B. Cztery timery A–D mają preskalery /4 /10 /16 /50 /64 /100 /200; USART dostaje zegar z Timera D.
/// Demo działa na zegarze MFP (2 457 600 Hz), więc jeden cykl demo to jeden cykl układu.
/// </summary>
public sealed class Mfp68901Demo : ChipDemo
{
    private static readonly string[] Prescalers = ["stop", "/4", "/10", "/16", "/50", "/64", "/100", "/200"];
    private static readonly int[] PrescalerValues = [0, 4, 10, 16, 50, 64, 100, 200];
    private static readonly string[] TimerNames = ["A", "B", "C", "D"];
    private static readonly int[] TimerChannel = [13, 8, 5, 4];
    private static readonly int[] GpipChannel = [0, 1, 2, 3, 6, 7, 14, 15];
    private static readonly string[] ChannelNames =
    [
        "GPIP0 (BUSY drukarki)", "GPIP1 (DCD)", "GPIP2 (CTS)", "GPIP3 (blitter)", "Timer D", "Timer C", "GPIP4 (IKBD/MIDI)", "GPIP5 (FDC/HDC)",
        "Timer B", "błąd nadawania", "bufor nadawczy pusty", "błąd odbioru", "bufor odbiorczy pełny", "Timer A", "GPIP6 (RI)", "GPIP7 (mono)",
    ];

    private Mfp68901 _mfp = new(Mfp68901.ClockHz);
    private List<byte> _sent = [];
    private string _lastUdr = "—";
    private string _lastAck = "—";

    public override string Id => "atarist.mfp68901";
    public override string Chip => "MFP 68901";
    public override string Group => "Atari ST / Wspólne";
    public override string Title => "MFP 68901 — timery A–D, przerwania, wektor i USART";
    public override string Description => "Układ wielofunkcyjny z Atari ST (i X68000): cztery timery z preskalerami, 8 linii GPIP z wyborem zbocza, 16 kanałów przerwań (maski IER/IMR, oczekujące IPR, w obsłudze ISR), wektor z rejestru VR (tryb AEI lub SEI zależnie od bitu S) i USART taktowany Timerem D. Kanały 15..8 są w rejestrach A, 7..0 w rejestrach B.";
    public override long ClockHz => Mfp68901.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("timer", "Timer", DemoParameterKind.Choice, 2, 0, 3, Choices: TimerNames.Select(static (n, i) => new DemoChoice(i, "Timer " + n)).ToArray()),
        new("prescaler", "Preskaler", DemoParameterKind.Choice, 5, 0, 7, Choices: Prescalers.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("count", "Wartość TxDR", DemoParameterKind.Number, 192, 1, 255),
        new("start", "Uruchom timer", DemoParameterKind.Action, 0),
        new("gpip", "Linie GPIP (wejście)", DemoParameterKind.Number, 255, 0, 255),
        new("aer", "AER: zbocze (1 = narastające)", DemoParameterKind.Number, 0, 0, 255),
        new("ddr", "DDR: kierunek (1 = wyjście)", DemoParameterKind.Number, 0, 0, 255),
        new("base", "Baza wektora (VR bity 7–4)", DemoParameterKind.Number, 4, 0, 15),
        new("sei", "Tryb SEI (VR bit 3 = 1)", DemoParameterKind.Toggle, 0),
        new("ack", "CPU: potwierdzenie przerwania", DemoParameterKind.Action, 0),
        new("eoi", "CPU: koniec obsługi (ISR = 0)", DemoParameterKind.Action, 0),
        new("data", "Bajt", DemoParameterKind.Number, 0x41, 0, 255),
        new("rx", "Odbiornik: nadejście bajtu", DemoParameterKind.Action, 0),
        new("tx", "Nadajnik: zapis UDR", DemoParameterKind.Action, 0),
        new("udr", "CPU: odczyt UDR", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("timers", "Timery A–D", "Timer liczy w dół co preskaler cykli MFP i po TxDR odliczeniach zgłasza przerwanie (A: kanał 13, B: 8, C: 5, D: 4), po czym ładuje się od nowa; tryb stop zatrzymuje licznik.",
            ParameterKeys: ["timer", "prescaler", "count", "start"]),
        new("gpip", "Linie GPIP", "Odczyt GPIP łączy wejścia (DDR = 0) z zatrzaskiem wyjść (DDR = 1); zbocze wybrane w AER zgłasza kanały 0, 1, 2, 3, 6, 7, 14 i 15.",
            ParameterKeys: ["gpip", "aer", "ddr"]),
        new("interrupts", "Maski i priorytety", "Przerwanie wymaga IER, IPR i IMR jednocześnie; kanały 15..8 (rejestry A) mają wyższy priorytet niż 7..0 (rejestry B), a w obrębie banku wyższy numer wygrywa. Potwierdzenie czyści IPR.",
            ParameterKeys: ["gpip", "aer", "base", "ack"]),
        new("vector", "Wektor VR i tryby AEI/SEI", "Bity 7–4 VR to baza wektora, bity 2–0 nie są zapisywane. W AEI (bit S = 0) potwierdzenie nie ustawia ISR; w SEI (S = 1) ustawia ISR i blokuje kanały o niższym priorytecie, aż CPU wpisze zero do ISR.",
            ParameterKeys: ["base", "sei", "gpip", "ack", "eoi"]),
        new("usart", "USART", "Odbiornik: bufor pełny (kanał 12), przepełnienie i błędy ramki lub parzystości (kanał 11), odczyt UDR zwalnia bufor. Nadajnik: Timer D = 9600 bodów, TBE po zapisie, bajt wychodzi po czasie znaku, potem UE.",
            ParameterKeys: ["data", "rx", "tx", "udr"]),
    ];

    protected override void OnReset()
    {
        _sent = [];
        _mfp = NewMfp(_sent);
        _lastUdr = "—";
        _lastAck = "—";
        ApplyVector();
        _mfp.Write(1, (byte)(int)Values["aer"]);
        _mfp.Write(2, (byte)(int)Values["ddr"]);
        _mfp.GpipInput = (byte)(int)Values["gpip"];
    }

    /// <summary>Świeży MFP z odblokowanymi wszystkimi kanałami, Timerem D na 9600 bodów oraz włączonym odbiornikiem i nadajnikiem.</summary>
    private static Mfp68901 NewMfp(List<byte> sent)
    {
        var mfp = new Mfp68901(Mfp68901.ClockHz);
        EnableAllChannels(mfp);
        ConfigureUsart(mfp);
        mfp.Transmitted += sent.Add;
        return mfp;
    }

    private static void EnableAllChannels(Mfp68901 mfp)
    {
        mfp.Write(3, 0xFF); mfp.Write(4, 0xFF); // IERA, IERB
        mfp.Write(9, 0xFF); mfp.Write(10, 0xFF); // IMRA, IMRB
    }

    private static void ConfigureUsart(Mfp68901 mfp)
    {
        mfp.Write(0x12, 2); // TDDR
        mfp.Write(0x0E, (byte)((mfp.Read(0x0E) & 0xF0) | 1)); // Timer D: /4 → 2 457 600 / (4·2·16·2) = 9600 bodów
        mfp.Write(0x14, 0x88); // UCR: 8N1, zegar /16
        mfp.Write(0x15, 0x01); // RSR: odbiornik włączony
        mfp.Write(0x16, 0x01); // TSR: nadajnik włączony
    }

    private void ApplyVector() => _mfp.Write(0x0B, VectorRegister(Values));

    private static byte VectorRegister(IReadOnlyDictionary<string, double> values) => (byte)(((int)values["base"] << 4) | (values["sei"] != 0 ? 0x08 : 0));

    private static void WriteTimerControl(Mfp68901 mfp, int timer, int mode)
    {
        switch (timer)
        {
            case 0: mfp.Write(0x0C, (byte)mode); break;
            case 1: mfp.Write(0x0D, (byte)mode); break;
            case 2: mfp.Write(0x0E, (byte)((mfp.Read(0x0E) & 0x0F) | (mode << 4))); break;
            default: mfp.Write(0x0E, (byte)((mfp.Read(0x0E) & 0xF0) | mode)); break;
        }
    }

    private static void StartTimer(Mfp68901 mfp, int timer, int mode, int count)
    {
        mfp.Write(0x0F + timer, (byte)(count & 0xFF));
        WriteTimerControl(mfp, timer, mode);
    }

    private static int PendingMask(Mfp68901 mfp) => (mfp.Read(5) << 8) | mfp.Read(6);

    private static string Channels(int mask) => mask == 0 ? "brak" : string.Join(' ', Enumerable.Range(0, 16).Reverse().Where(c => (mask & (1 << c)) != 0).Select(static c => c.ToString(CultureInfo.InvariantCulture)));

    protected override void OnStep(long cycles)
    {
        var before = PendingMask(_mfp);
        _mfp.Advance(cycles);
        var raised = PendingMask(_mfp) & ~before;
        for (var channel = 15; channel >= 0 && raised != 0; channel--)
            if ((raised & (1 << channel)) != 0) Record("IPR", $"kanał {channel}: {ChannelNames[channel]}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var values = Values;
        switch (key)
        {
            case "base" or "sei":
                ApplyVector();
                break;
            case "gpip":
                _mfp.GpipInput = (byte)(int)value;
                RecordRaised("GPIP");
                break;
            case "aer":
                _mfp.Write(1, (byte)(int)value);
                break;
            case "ddr":
                _mfp.Write(2, (byte)(int)value);
                break;
            case "start" when value != 0:
                var timer = (int)values["timer"];
                StartTimer(_mfp, timer, (int)values["prescaler"], (int)values["count"]);
                Record("TCR", $"Timer {TimerNames[timer]}: {Prescalers[(int)values["prescaler"]]}, TxDR = {(int)values["count"]}");
                break;
            case "ack" when value != 0:
                var vector = _mfp.Acknowledge();
                _lastAck = vector == 0xFF ? "przerwanie rozbieżne (FF)" : $"{vector:X2} (kanał {vector & 0x0F})";
                Record("IACK", $"CPU dostał wektor {_lastAck}");
                break;
            case "eoi" when value != 0:
                _mfp.Write(7, 0); _mfp.Write(8, 0);
                Record("ISR", "koniec obsługi: ISRA = ISRB = 0");
                break;
            case "rx" when value != 0:
                _mfp.Receive((byte)(int)values["data"]);
                Record("RxD", $"odbiornik: {(int)values["data"]:X2}");
                RecordRaised("USART");
                break;
            case "tx" when value != 0:
                _mfp.Write(0x17, (byte)(int)values["data"]);
                Record("UDR", $"CPU zapisał {(int)values["data"]:X2}");
                break;
            case "udr" when value != 0:
                var received = _mfp.Read(0x17);
                _lastUdr = $"{received:X2}";
                Record("UDR", $"CPU odczytał {received:X2}");
                break;
        }
    }

    private void RecordRaised(string source) => Record(source, $"oczekujące kanały: {Channels(PendingMask(_mfp))}");

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "timers" => TimerChecks(),
        "gpip" => GpipChecks(),
        "interrupts" => InterruptChecks(),
        "vector" => VectorChecks(),
        "usart" => UsartChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> TimerChecks()
    {
        const int count = 3;
        for (var timer = 0; timer < 4; timer++)
        {
            var channel = TimerChannel[timer];
            var good = true;
            string actual = "wszystkie okresy zgodne";
            for (var mode = 1; mode < 8 && good; mode++)
            {
                var mfp = new Mfp68901(Mfp68901.ClockHz);
                StartTimer(mfp, timer, mode, count);
                var period = PrescalerValues[mode] * count;
                mfp.Advance(period - 1);
                var early = (PendingMask(mfp) & (1 << channel)) != 0;
                mfp.Advance(1);
                var onTime = (PendingMask(mfp) & (1 << channel)) != 0;
                if (early || !onTime) { good = false; actual = $"preskaler {Prescalers[mode]}: przed czasem = {early}, na czas = {onTime}"; }
            }
            yield return DemoCheck.True($"Timer {TimerNames[timer]}: przerwanie (kanał {channel}) dokładnie po preskaler × TxDR cyklach, 7 preskalerów", good, "zgłoszenie w cyklu preskaler·TxDR, nie wcześniej", actual);
        }

        var stopped = new Mfp68901(Mfp68901.ClockHz);
        StartTimer(stopped, 2, 0, 1);
        stopped.Advance(100_000);
        yield return DemoCheck.Equal("Tryb stop (TCDCR = 0) nie liczy", 0, PendingMask(stopped));

        var reload = new Mfp68901(Mfp68901.ClockHz);
        StartTimer(reload, 0, 1, 5);
        reload.Advance(20);
        reload.Write(5, 0x00); // zerowanie IPRA
        reload.Advance(20);
        yield return DemoCheck.True("Po przepełnieniu licznik ładuje się od nowa i zgłasza kolejne przerwanie", (PendingMask(reload) & (1 << 13)) != 0, "kanał 13 znów oczekuje", Channels(PendingMask(reload)));

        var counter = new Mfp68901(Mfp68901.ClockHz);
        StartTimer(counter, 1, 3, 9); // Timer B, /16
        counter.Advance(32);
        yield return DemoCheck.Equal("Odczyt TBDR zwraca bieżący licznik (9 − 2 odliczenia)", (byte)7, counter.Read(0x10));
    }

    private static IEnumerable<DemoCheck> GpipChecks()
    {
        var mfp = new Mfp68901(Mfp68901.ClockHz);
        mfp.Write(0, 0xA5); // zatrzask wyjść
        mfp.Write(2, 0x0F); // dolna tetrada = wyjścia
        mfp.GpipInput = 0x5C;
        yield return DemoCheck.Equal("GPIP: wejścia z DDR = 0, zatrzask z DDR = 1", (byte)0x55, mfp.Read(0));

        for (var pin = 0; pin < 8; pin++)
        {
            var m = new Mfp68901(Mfp68901.ClockHz);
            m.Write(1, 0x00); // zbocze opadające
            m.GpipInput = (byte)(0xFF & ~(1 << pin));
            var expected = 1 << GpipChannel[pin];
            yield return DemoCheck.Equal($"GPIP{pin} (opadające) zgłasza kanał {GpipChannel[pin]}", Channels(expected), Channels(PendingMask(m)));
        }

        var rising = new Mfp68901(Mfp68901.ClockHz);
        rising.Write(1, 0xFF);
        rising.GpipInput = 0x00;
        var fallingIgnored = PendingMask(rising);
        rising.GpipInput = 0xFF;
        yield return DemoCheck.True("AER = 1: zbocze opadające jest ignorowane, narastające zgłasza wszystkie 8 kanałów", fallingIgnored == 0 && PendingMask(rising) == 0xC0CF, "0 po opadającym, kanały 15 14 7 6 3 2 1 0 po narastającym", $"{Channels(fallingIgnored)} / {Channels(PendingMask(rising))}");

        var falling = new Mfp68901(Mfp68901.ClockHz);
        falling.Write(1, 0x00);
        falling.GpipInput = 0x00;
        falling.Write(5, 0); falling.Write(6, 0);
        falling.GpipInput = 0xFF;
        yield return DemoCheck.Equal("AER = 0: zbocze narastające nic nie zgłasza", 0, PendingMask(falling));
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        var mfp = new Mfp68901(Mfp68901.ClockHz);
        mfp.Write(1, 0x00);
        mfp.GpipInput = 0x7F; // GPIP7 → kanał 15
        yield return DemoCheck.True("IER = 0: oczekujący kanał nie zgłasza przerwania", !mfp.InterruptPending, "brak przerwania", $"poziom {mfp.InterruptLevel}");
        mfp.Write(3, 0x80);
        yield return DemoCheck.True("IER = 1, IMR = 0: kanał jest zamaskowany", !mfp.InterruptPending, "brak przerwania", $"poziom {mfp.InterruptLevel}");
        mfp.Write(9, 0x80);
        yield return DemoCheck.True("IER = 1 i IMR = 1: przerwanie na poziomie 6", mfp.InterruptPending && mfp.InterruptLevel == 6, "poziom 6", $"poziom {mfp.InterruptLevel}");
        yield return DemoCheck.Equal("Wektor: baza VR (0x40) + numer kanału 15", (byte)0x4F, mfp.Acknowledge());
        yield return DemoCheck.True("Potwierdzenie czyści IPR i przerwanie znika", PendingMask(mfp) == 0 && !mfp.InterruptPending, "IPR = 0", Channels(PendingMask(mfp)));
        yield return DemoCheck.Equal("Bez oczekujących kanałów potwierdzenie zwraca wektor rozbieżny", (byte)0xFF, mfp.Acknowledge());

        var order = new Mfp68901(Mfp68901.ClockHz);
        EnableAllChannels(order);
        order.Write(1, 0x00);
        order.GpipInput = 0x2E; // GPIP0, GPIP4, GPIP6, GPIP7 opadają → kanały 0, 6, 14, 15
        var vectors = new List<string>();
        for (var i = 0; i < 5; i++) vectors.Add($"{order.Acknowledge():X2}");
        yield return DemoCheck.Equal("Kolejność potwierdzeń: 15, 14, 6, 0, potem wektor rozbieżny", "4F 4E 46 40 FF", string.Join(' ', vectors));

        var banks = new Mfp68901(Mfp68901.ClockHz);
        banks.Write(1, 0x00);
        banks.Write(3, 0x80); banks.Write(9, 0x80); // IERA/IMRA: kanał 15
        banks.Write(4, 0x01); banks.Write(10, 0x01); // IERB/IMRB: kanał 0
        banks.GpipInput = 0x7E;
        yield return DemoCheck.True("Kanał 15 jest w IPRA (bit 7), kanał 0 w IPRB (bit 0)", banks.Read(5) == 0x80 && banks.Read(6) == 0x01, "IPRA = 80, IPRB = 01", $"IPRA = {banks.Read(5):X2}, IPRB = {banks.Read(6):X2}");
        banks.Write(5, 0x7F);
        yield return DemoCheck.Equal("Zapis zera do bitu IPR kasuje oczekujące przerwanie", (byte)0x00, banks.Read(5));
    }

    private static IEnumerable<DemoCheck> VectorChecks()
    {
        var mfp = new Mfp68901(Mfp68901.ClockHz);
        mfp.Write(0x0B, 0xFF);
        yield return DemoCheck.Equal("VR: bity 2–0 nie są zapisywane", (byte)0xF8, mfp.Read(0x0B));

        foreach (var baseNibble in new[] { 0x4, 0xB })
        {
            var m = new Mfp68901(Mfp68901.ClockHz);
            EnableAllChannels(m);
            m.Write(0x0B, (byte)(baseNibble << 4));
            m.Write(1, 0x00);
            m.GpipInput = 0xDF; // GPIP5 → kanał 7
            yield return DemoCheck.Equal($"Baza {baseNibble:X}0: wektor kanału 7", (byte)((baseNibble << 4) | 7), m.Acknowledge());
        }

        var aei = new Mfp68901(Mfp68901.ClockHz);
        EnableAllChannels(aei);
        aei.Write(0x0B, 0x40); // S = 0
        aei.Write(1, 0x00);
        aei.GpipInput = 0xEF; // GPIP4 → kanał 6
        aei.Acknowledge();
        yield return DemoCheck.Equal("AEI (S = 0): potwierdzenie nie ustawia ISR", (byte)0, aei.Read(8));

        var sei = new Mfp68901(Mfp68901.ClockHz);
        EnableAllChannels(sei);
        sei.Write(0x0B, 0x48); // S = 1
        sei.Write(1, 0x00);
        sei.GpipInput = 0xEF; // kanał 6
        var first = sei.Acknowledge();
        yield return DemoCheck.True("SEI (S = 1): potwierdzenie ustawia ISR kanału 6 (ISRB bit 6)", first == 0x46 && sei.Read(8) == 0x40, "wektor 46, ISRB = 40", $"wektor {first:X2}, ISRB = {sei.Read(8):X2}");
        sei.GpipInput = 0xEE; // GPIP0 → kanał 0 (niższy priorytet)
        yield return DemoCheck.Equal("SEI: kanał o niższym priorytecie jest blokowany przez ISR", (byte)0xFF, sei.Acknowledge());
        sei.GpipInput = 0xAE; // GPIP6 opada → kanał 14 (wyższy priorytet)
        yield return DemoCheck.True("SEI: kanał o wyższym priorytecie przechodzi mimo ISR", sei.InterruptPending, "przerwanie oczekuje", $"poziom {sei.InterruptLevel}");
        sei.Acknowledge();
        sei.Write(7, 0x00); sei.Write(8, 0x00); // CPU kończy obsługę kanałów 14 i 6
        yield return DemoCheck.Equal("Po wpisaniu zera do ISR kanał 0 zostaje obsłużony", (byte)0x40, sei.Acknowledge());
    }

    private static IEnumerable<DemoCheck> UsartChecks()
    {
        var off = new Mfp68901(Mfp68901.ClockHz);
        off.Receive(0x11);
        yield return DemoCheck.True("Odbiornik wyłączony (RSR bit 0 = 0) ignoruje znak", !off.ReceiveBufferFull && PendingMask(off) == 0, "bufor pusty", $"BF = {off.ReceiveBufferFull}");

        var mfp = new Mfp68901(Mfp68901.ClockHz);
        mfp.Write(0x15, 0x01);
        mfp.Receive(0x41);
        yield return DemoCheck.True("Znak: RSR bit 7 (BF) i kanał 12 w IPRA bit 4", (mfp.Read(0x15) & 0x80) != 0 && mfp.Read(5) == 0x10, "BF = 1, IPRA = 10", $"RSR = {mfp.Read(0x15):X2}, IPRA = {mfp.Read(5):X2}");
        mfp.Receive(0x42);
        var rsr = mfp.Read(0x15);
        yield return DemoCheck.True("Drugi znak bez odczytu UDR: przepełnienie (RSR bit 6) i kanał 11", (rsr & 0x40) != 0 && (mfp.Read(5) & 0x08) != 0, "OE = 1, IPRA bit 3", $"RSR = {rsr:X2}, IPRA = {mfp.Read(5):X2}");
        yield return DemoCheck.Equal("Odczyt RSR kasuje flagę przepełnienia", 0, mfp.Read(0x15) & 0x40);
        yield return DemoCheck.Equal("UDR zwraca pierwszy znak (drugi przepadł)", (byte)0x41, mfp.Read(0x17));
        yield return DemoCheck.Equal("Odczyt UDR zwalnia bufor (BF = 0)", 0, mfp.Read(0x15) & 0x80);

        var errors = new Mfp68901(Mfp68901.ClockHz);
        errors.Write(0x15, 0x01);
        errors.Receive(0x00, framingError: true);
        yield return DemoCheck.True("Błąd ramki: RSR bit 4 (FE) i kanał 11", (errors.Read(0x15) & 0x10) != 0 && (errors.Read(5) & 0x08) != 0, "FE = 1, IPRA bit 3", $"RSR = {errors.Read(0x15):X2}");
        errors.Read(0x17);
        errors.Receive(0x00, parityError: true);
        yield return DemoCheck.True("Błąd parzystości: RSR bit 5 (PE)", (errors.Read(0x15) & 0x20) != 0, "PE = 1", $"RSR = {errors.Read(0x15):X2}");

        var sent = new List<byte>();
        var tx = NewMfp(sent);
        yield return DemoCheck.Equal("Timer D (TDDR = 2, /4) i UCR = 88 dają 9600 bodów", 9600, tx.SerialBaudRate);
        yield return DemoCheck.Equal("Po włączeniu nadajnika TBE = 1", 0x80, tx.Read(0x16) & 0x80);
        tx.Write(0x17, 0xA5);
        yield return DemoCheck.Equal("Zapis UDR zajmuje bufor (TBE = 0)", 0, tx.Read(0x16) & 0x80);
        tx.Advance(1000);
        yield return DemoCheck.Equal("Znak nie wychodzi przed upływem czasu ramki", 0, sent.Count);
        tx.Advance(6000);
        yield return DemoCheck.Equal("Po czasie ramki (10 bitów × 256 cykli) bajt wyszedł", "A5", string.Join(' ', sent.Select(static b => $"{b:X2}")));
        var tsr = tx.Read(0x16);
        yield return DemoCheck.True("Po ramce TBE = 1 i UE (TSR bit 6) = 1, linia w stanie spoczynku", (tsr & 0xC0) == 0xC0 && tx.SerialOutput, "TSR = C0, TxD = 1", $"TSR = {tsr:X2}, TxD = {(tx.SerialOutput ? 1 : 0)}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var mfp = _mfp;
        // UDR, RSR i TSR pomijam: odczyt przez Read zmienia stan układu (zwalnia bufor, kasuje flagi).
        RegisterView R(string name, int index, string? text = null) => new(name, index, mfp.Read(index), text);
        var pending = PendingMask(mfp);
        return
        [
            R("GPIP", 0), R("AER", 1), R("DDR", 2),
            R("IERA", 3, "kanały 15..8"), R("IERB", 4, "kanały 7..0"),
            R("IPRA", 5, "kanały 15..8"), R("IPRB", 6, "kanały 7..0"),
            R("ISRA", 7, "kanały 15..8"), R("ISRB", 8, "kanały 7..0"),
            R("IMRA", 9, "kanały 15..8"), R("IMRB", 10, "kanały 7..0"),
            R("VR", 11, (mfp.Read(11) & 0x08) != 0 ? "SEI" : "AEI"),
            R("TACR", 0x0C, TimerText(mfp.Read(0x0C) & 7)), R("TBCR", 0x0D, TimerText(mfp.Read(0x0D) & 7)),
            R("TCDCR", 0x0E, $"C {TimerText((mfp.Read(0x0E) >> 4) & 7)}, D {TimerText(mfp.Read(0x0E) & 7)}"),
            R("TADR", 0x0F, "licznik"), R("TBDR", 0x10, "licznik"), R("TCDR", 0x11, "licznik"), R("TDDR", 0x12, "licznik"),
            R("UCR", 0x14, $"{mfp.SerialBaudRate} bodów"),
            new("RSR", 0x15, (byte)((mfp.ReceiveEnabled ? 1 : 0) | (mfp.ReceiveBufferFull ? 0x80 : 0)), mfp.ReceiveBufferFull ? "bufor pełny" : mfp.ReceiveEnabled ? "gotowy" : "wyłączony"),
            new("IRQ", 0x20, (byte)(mfp.InterruptPending ? mfp.InterruptLevel : 0), mfp.InterruptPending ? $"oczekują: {Channels(pending)}" : "brak"),
        ];
    }

    private static string TimerText(int mode) => Prescalers[mode];

    protected override string? ReadText() => $"IPR: {Channels(PendingMask(_mfp))}; ostatni wektor: {_lastAck}; UDR: {_lastUdr}; wysłano {_sent.Count.ToString(CultureInfo.InvariantCulture)} bajtów";
}
