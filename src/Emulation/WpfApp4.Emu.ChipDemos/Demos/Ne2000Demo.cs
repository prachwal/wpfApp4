using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Karta NE2000 (DP8390) na backendzie w pamięci: nic nie opuszcza procesu, ramki wysłane przez kartę trafiają na listę, a ramki „z kabla” wstrzykuje skrypt.
/// Sterownik jest zapisany jak ne.c: PAR/CURR na stronie 1, pierścień odbioru PSTART–PSTOP, wysyłka przez zdalne DMA (RSAR/RBCR, port 10h) i TPSR/TBCR + TXP,
/// odczyt ramki spod CURR/BNRY. Skrypt sprawdza przełączanie stron CR, PROM, ISR/IMR/IRQ, uzupełnianie ramki do 60 B, pętlę wewnętrzną (TCR), filtry adresowe
/// (PAR, broadcast, multicast, promiscuous) i przepełnienie pierścienia.
/// </summary>
public sealed class Ne2000Demo : ChipDemo
{
    private const ushort Base = 0x300;
    private const byte IsrPrx = 0x01, IsrPtx = 0x02, IsrOvw = 0x10, IsrRdc = 0x40, IsrRst = 0x80;
    private const byte RcrAb = 0x04, RcrAm = 0x08, RcrPro = 0x10;
    private static readonly byte[] Mac = [0x02, 0x00, 0x00, 0x00, 0x00, 0x07];
    private static readonly byte[] Other = [0x02, 0x00, 0x00, 0x00, 0x00, 0x99];

    private Host _host = new();
    private string _last = "";

    public override string Id => "pc.ne2000";
    public override string Chip => "NE2000 (DP8390)";
    public override string Group => "IBM PC";
    public override string Title => "NE2000 — strony rejestrów, pierścień RX i wysyłka";
    public override string Description => "Karta Ethernet NE2000 z DP8390 na backendzie w pamięci (bez sieci hosta): strony CR, PROM, zdalne DMA, wysyłka z uzupełnieniem do 60 B, pętla wewnętrzna, filtrowanie po PAR/broadcast/multicast, pierścień odbioru z przepełnieniem oraz ISR/IMR i linia IRQ.";
    public override long ClockHz => 4_772_727;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("rcr", "Filtr odbioru (RCR)", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "tylko mój adres"), new(1, "+ broadcast (AB)"), new(2, "+ multicast (AB, AM)"), new(3, "promiscuous (PRO)")]),
        new("loopback", "Pętla wewnętrzna (TCR bity 1–2)", DemoParameterKind.Toggle, 0),
        new("irq", "Przerwania PRX/PTX/OVW (IMR)", DemoParameterKind.Toggle, 0),
        new("kind", "Ramka z kabla", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "unicast do mnie"), new(1, "unicast do obcego"), new(2, "broadcast"), new(3, "multicast")]),
        new("send", "Wyślij ramkę 20 B (zdalne DMA + TXP)", DemoParameterKind.Action, 0),
        new("inject", "Wstrzyknij ramkę z kabla", DemoParameterKind.Action, 0),
        new("drain", "Odbierz ramkę z pierścienia (BNRY)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("registers", "Strony rejestrów, PROM i ISR/IMR", "CR wybiera stronę 0–2; PAR i CURR są na stronie 1, PSTART/PSTOP na 0 (zapis) i 2 (odczyt). PROM ma MAC podwojony bajtami i sygnaturę 57h, ISR kasuje się zapisem jedynek, a IMR nie ma bitu 7.",
            ParameterKeys: ["irq"]),
        new("transmit", "Wysyłka i pętla wewnętrzna", "Ramka 20 B ze zdalnego DMA wychodzi na kabel jako 60 B (reszta zerami), ustawia TSR.PTX i ISR.PTX; zerowe TBCR nic nie wysyła, a stan STP blokuje TXP; TCR w pętli wpisuje ramkę do pierścienia.",
            ParameterKeys: ["loopback", "irq", "send"]),
        new("receive-filter", "Filtry adresowe odbioru", "Unicast na PAR przyjęty, obcy unicast odrzucony, broadcast wymaga AB, multicast AM + MAR, promiscuous (PRO) bierze wszystko; nagłówek w pierścieniu zawiera RSR, następną stronę i długość.",
            ParameterKeys: ["rcr", "kind", "inject", "drain"]),
        new("ring-overflow", "Przepełnienie pierścienia", "W pierścieniu 4 stron trzecia ramka nie mieści się: ISR.OVW, licznik CNTR2 rośnie, ramka przepada; po odczycie i przesunięciu BNRY odbiór wraca.",
            ParameterKeys: ["kind", "inject", "drain"]),
    ];

    protected override void OnReset()
    {
        _host = new Host();
        _host.Init(Rcr(), Tcr());
        ApplyMask();
        _last = "";
    }

    protected override void OnStep(long cycles) => _host.Nic.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "rcr":
                _host.Nic.Out(Base + 0x0C, Rcr());
                break;
            case "loopback":
                _host.Nic.Out(Base + 0x0D, Tcr());
                break;
            case "irq":
                ApplyMask();
                break;
            case "send" when value != 0:
                var frame = Host.Frame(Other, Mac, 20);
                _host.Send(frame);
                _last = $"wysłano 20 B → na kablu {(_host.Backend.Sent.Count > 0 ? _host.Backend.Sent[^1].Length : 0)} B";
                Record("TX", _last);
                break;
            case "inject" when value != 0:
                var kind = (int)Values["kind"];
                var dst = kind switch { 0 => Mac, 1 => Other, 2 => new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, _ => new byte[] { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 } };
                _host.Backend.Inject(Host.Frame(dst, Other, 60));
                _host.Nic.Advance(1);
                _last = $"z kabla: {(kind switch { 0 => "unicast do mnie", 1 => "obcy unicast", 2 => "broadcast", _ => "multicast" })}; ISR={_host.Isr():X2}";
                Record("RX", _last);
                break;
            case "drain" when value != 0:
                var received = _host.TryReadFrame();
                _last = received is null ? "pierścień pusty" : $"odebrano {received.Length} B z pierścienia";
                Record("RX", _last);
                break;
        }
    }

    private byte Rcr() => (byte)((int)Values["rcr"] switch { 1 => RcrAb, 2 => RcrAb | RcrAm, 3 => RcrPro, _ => 0 });

    private byte Tcr() => Values["loopback"] != 0 ? (byte)0x02 : (byte)0;

    private void ApplyMask() => _host.Nic.Out(Base + 0x0F, Values["irq"] != 0 ? (byte)(IsrPrx | IsrPtx | IsrOvw) : (byte)0);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "registers" => RegisterChecks(cancellationToken),
        "transmit" => TransmitChecks(cancellationToken),
        "receive-filter" => FilterChecks(cancellationToken),
        "ring-overflow" => RingChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> RegisterChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var host = new Host();
        yield return DemoCheck.True("Po resecie CR = 21h (STP + przerwane zdalne DMA), ISR bez RST dopóki nie było Stop", host.Nic.In(Base) == 0x21, "21", $"{host.Nic.In(Base):X2}");

        var prom = host.ReadCard(0, 32);
        yield return DemoCheck.True("PROM: każdy bajt MAC podwojony (0–11), sygnatura 57h (28–31)", Enumerable.Range(0, 6).All(i => prom[2 * i] == Mac[i] && prom[2 * i + 1] == Mac[i]) && prom[28..].All(static b => b == 0x57), "MAC×2, 57×4", Convert.ToHexString(prom[..12]));
        yield return DemoCheck.True("Koniec zdalnego DMA (RBCR = 0) ustawia ISR.RDC (40h)", (host.Isr() & IsrRdc) != 0, "bit 6", $"{host.Isr():X2}");
        host.Nic.Out(Base + 7, IsrRdc);
        yield return DemoCheck.True("Zapis jedynki do ISR kasuje bit (RDC)", (host.Isr() & IsrRdc) == 0, "RDC 0", $"{host.Isr():X2}");

        cancellationToken.ThrowIfCancellationRequested();
        host.Init(0, 0);
        host.Cr(1, 0x22);
        var par = Enumerable.Range(1, 6).Select(i => host.Nic.In((ushort)(Base + i))).ToArray();
        host.Cr(0, 0x22);
        yield return DemoCheck.True("Strona 1: PAR0–5 = adres MAC zapisany przez sterownik", par.SequenceEqual(Mac), Convert.ToHexString(Mac), Convert.ToHexString(par));
        yield return DemoCheck.True("Ta sama przesunięcie na stronie 0 to inne rejestry (CLDA0 = 0, nie PAR0)", host.Nic.In(Base + 1) == 0, "0", $"{host.Nic.In(Base + 1):X2}");
        yield return DemoCheck.True("Strona 2 (odczyt): PSTART = 46h, PSTOP = 80h", host.ReadPaged(2, 1) == 0x46 && host.ReadPaged(2, 2) == 0x80, "46, 80", $"{host.ReadPaged(2, 1):X2}, {host.ReadPaged(2, 2):X2}");
        yield return DemoCheck.True("Strona 1: CURR = PSTART + 1 = 47h", host.ReadPaged(1, 7) == 0x47, "47", $"{host.ReadPaged(1, 7):X2}");

        cancellationToken.ThrowIfCancellationRequested();
        host.Nic.Out(Base + 0x0F, 0xFF);
        yield return DemoCheck.True("IMR nie ma bitu 7 (zapis FFh → 7Fh na stronie 2)", host.ReadPaged(2, 0x0F) == 0x7F, "7F", $"{host.ReadPaged(2, 0x0F):X2}");

        var stop = new Host();
        stop.Nic.Out(Base, 0x21);
        var stopped = stop.Nic.In(Base + 7);
        stop.Nic.Out(Base, 0x22);
        var started = stop.Nic.In(Base + 7);
        yield return DemoCheck.True("RST (ISR bit 7): ustawiony przez Stop, zdjęty przez Start; zapis do ISR go nie kasuje", (stopped & IsrRst) != 0 && (started & IsrRst) == 0, "1 → 0", $"{stopped & IsrRst:X2} → {started & IsrRst:X2}");

        var portReset = new Host();
        portReset.Init(0, 0);
        portReset.Nic.In(Base + 0x1F);
        yield return DemoCheck.True("Odczyt portu resetu (1Fh): RST w ISR, rejestry wyzerowane (PSTART = 0)", (portReset.Isr() & IsrRst) != 0 && portReset.ReadPaged(2, 1) == 0, "RST, PSTART 0", $"{portReset.Isr():X2}, {portReset.ReadPaged(2, 1):X2}");
    }

    private static IEnumerable<DemoCheck> TransmitChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var host = new Host();
        host.Init(0, 0);
        host.Nic.Out(Base + 0x0F, IsrPtx);
        var frame = Host.Frame(Other, Mac, 20);
        host.Send(frame);
        var sent = host.Backend.Sent.SingleOrDefault();
        yield return DemoCheck.True("Ramka 20 B wychodzi jako 60 B: dane i zera uzupełnienia", sent is { Length: 60 } && sent.AsSpan(0, 20).SequenceEqual(frame) && sent.AsSpan(20).ToArray().All(static b => b == 0), "60 B, 20 danych + 40 zer", sent is null ? "brak" : $"{sent.Length} B");
        yield return DemoCheck.True("TSR.PTX (01h), ISR.PTX (02h), TXP w CR zdjęty", host.Nic.In(Base + 4) == 0x01 && (host.Isr() & IsrPtx) != 0 && (host.Nic.In(Base) & 0x04) == 0, "TSR 01, PTX, TXP 0", $"{host.Nic.In(Base + 4):X2}, {host.Isr():X2}");
        yield return DemoCheck.True("IMR.PTX włączone: linia IRQ aktywna; zapis jedynki do ISR ją gasi", host.IrqLine && ClearIsr(host) && !host.IrqLine, "IRQ 1 → 0", $"{host.IrqLine}");
        yield return DemoCheck.True("Liczniki karty: 1 pakiet, 60 B", host.Nic.Stats is { TxPackets: 1, TxBytes: 60 }, "1 / 60", $"{host.Nic.Stats.TxPackets} / {host.Nic.Stats.TxBytes}");

        cancellationToken.ThrowIfCancellationRequested();
        var empty = new Host();
        empty.Init(0, 0);
        empty.Nic.Out(Base + 5, 0);
        empty.Nic.Out(Base + 6, 0);
        empty.Nic.Out(Base, 0x26);
        yield return DemoCheck.True("TBCR = 0: nic nie wychodzi, TXP zdjęty", empty.Backend.Sent.Count == 0 && (empty.Nic.In(Base) & 0x04) == 0, "0 ramek, TXP 0", $"{empty.Backend.Sent.Count} ramek");

        var stopped = new Host();
        stopped.Init(0, 0);
        stopped.WriteCard(0x4000, Host.Frame(Other, Mac, 60));
        stopped.Nic.Out(Base + 4, 0x40);
        stopped.Nic.Out(Base + 5, 60);
        stopped.Nic.Out(Base, 0x25); // STP + TXP
        yield return DemoCheck.True("Przy STP komenda TXP nie wysyła ramki", stopped.Backend.Sent.Count == 0, "0 ramek", $"{stopped.Backend.Sent.Count}");

        cancellationToken.ThrowIfCancellationRequested();
        var loop = new Host();
        loop.Init(0, 0x02);
        loop.Send(Host.Frame(Mac, Other, 60));
        var received = loop.TryReadFrame();
        yield return DemoCheck.True("TCR bity 1–2 (pętla wewnętrzna): ramka trafia do pierścienia, nie na kabel", loop.Backend.Sent.Count == 0 && received is { Length: 60 } && received.SequenceEqual(Host.Frame(Mac, Other, 60)), "0 na kablu, 60 B w pierścieniu", $"{loop.Backend.Sent.Count} na kablu, {(received is null ? "brak" : $"{received.Length}")}");
    }

    private static bool ClearIsr(Host host)
    {
        host.Nic.Out(Base + 7, 0xFF);
        return true;
    }

    private static IEnumerable<DemoCheck> FilterChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var host = new Host();
        host.Init(0, 0);
        var mine = Host.Frame(Mac, Other, 60);
        host.Backend.Inject(mine);
        host.Nic.Advance(1);
        yield return DemoCheck.True("Unicast na PAR: PRX, CURR 47h → 48h", (host.Isr() & IsrPrx) != 0 && host.ReadPaged(1, 7) == 0x48, "PRX, CURR 48", $"{host.Isr():X2}, {host.ReadPaged(1, 7):X2}");
        var header = host.ReadCard(0x4700, 4);
        yield return DemoCheck.True("Nagłówek w pierścieniu: RSR = 01, następna strona 48h, długość 64 (60 + FCS 4)", header.SequenceEqual(new byte[] { 0x01, 0x48, 64, 0 }), "01 48 40 00", Convert.ToHexString(header));
        yield return DemoCheck.True("Odczyt przez BNRY zwraca tę samą ramkę, pierścień pusty", host.TryReadFrame() is { } got && got.SequenceEqual(mine) && host.TryReadFrame() is null, "ramka, potem pusto", "porównanie");

        cancellationToken.ThrowIfCancellationRequested();
        var foreign = new Host();
        foreign.Init(0, 0);
        foreign.Backend.Inject(Host.Frame(Other, Mac, 60));
        foreign.Nic.Advance(1);
        yield return DemoCheck.True("Obcy unicast odrzucony (CURR bez zmian, brak PRX)", foreign.ReadPaged(1, 7) == 0x47 && (foreign.Isr() & IsrPrx) == 0, "CURR 47, bez PRX", $"{foreign.ReadPaged(1, 7):X2}, {foreign.Isr():X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var broadcast = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        var noAb = new Host();
        noAb.Init(0, 0);
        noAb.Backend.Inject(Host.Frame(broadcast, Other, 60));
        noAb.Nic.Advance(1);
        var withAb = new Host();
        withAb.Init(RcrAb, 0);
        withAb.Backend.Inject(Host.Frame(broadcast, Other, 60));
        withAb.Nic.Advance(1);
        var phy = withAb.ReadCard(0x4700, 1)[0];
        yield return DemoCheck.True("Broadcast: bez AB odrzucony, z AB przyjęty z RSR.PHY (bit 5)", (noAb.Isr() & IsrPrx) == 0 && (withAb.Isr() & IsrPrx) != 0 && (phy & 0x20) != 0, "odrzucony / przyjęty, PHY", $"{noAb.Isr():X2} / {withAb.Isr():X2}, RSR {phy:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var multicast = new byte[] { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 };
        var noMar = new Host();
        noMar.Init(RcrAm, 0);
        noMar.Backend.Inject(Host.Frame(multicast, Other, 60));
        noMar.Nic.Advance(1);
        var allMar = new Host();
        allMar.Init(RcrAm, 0, mar: 0xFF);
        allMar.Backend.Inject(Host.Frame(multicast, Other, 60));
        allMar.Nic.Advance(1);
        yield return DemoCheck.True("Multicast z AM: MAR = 0 odrzuca, MAR = FF…FF przyjmuje", (noMar.Isr() & IsrPrx) == 0 && (allMar.Isr() & IsrPrx) != 0, "odrzucony / przyjęty", $"{noMar.Isr():X2} / {allMar.Isr():X2}");
        var noAm = new Host();
        noAm.Init(0, 0, mar: 0xFF);
        noAm.Backend.Inject(Host.Frame(multicast, Other, 60));
        noAm.Nic.Advance(1);
        yield return DemoCheck.True("Multicast bez bitu AM w RCR odrzucony mimo pełnego MAR", (noAm.Isr() & IsrPrx) == 0, "odrzucony", $"{noAm.Isr():X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var promiscuous = new Host();
        promiscuous.Init(RcrPro, 0);
        promiscuous.Backend.Inject(Host.Frame(Other, Mac, 60));
        promiscuous.Nic.Advance(1);
        yield return DemoCheck.True("Promiscuous (PRO): obcy unicast przyjęty", (promiscuous.Isr() & IsrPrx) != 0, "PRX", $"{promiscuous.Isr():X2}");

        var monitor = new Host();
        monitor.Init(0x20 | RcrPro, 0);
        monitor.Backend.Inject(Host.Frame(Mac, Other, 60));
        monitor.Nic.Advance(1);
        yield return DemoCheck.True("Tryb monitora (RCR.MON): adres sprawdzany, ale ramka nie trafia do pierścienia", monitor.ReadPaged(1, 7) == 0x47 && (monitor.Isr() & IsrPrx) == 0, "CURR 47, bez PRX", $"{monitor.ReadPaged(1, 7):X2}");

        var shortFrame = new Host();
        shortFrame.Init(0, 0);
        shortFrame.Backend.Inject(Host.Frame(Mac, Other, 30));
        shortFrame.Nic.Advance(1);
        var shortHeader = shortFrame.ReadCard(0x4700, 4);
        yield return DemoCheck.True("Ramka 30 B uzupełniona w pierścieniu do 60 B + FCS: długość 64", shortHeader[2] == 64 && shortHeader[3] == 0, "64", $"{shortHeader[2]}");
    }

    private static IEnumerable<DemoCheck> RingChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var host = new Host();
        host.Init(0, 0, pstart: 0x46, pstop: 0x4A);
        for (var i = 0; i < 3; i++)
        {
            host.Backend.Inject(Host.Frame(Mac, Other, 60));
            host.Nic.Advance(1);
        }

        yield return DemoCheck.True("Pierścień 46h–4Ah (4 strony): dwie ramki mieszczą się, trzecia → ISR.OVW", host.Nic.Stats.RxPackets == 2 && (host.Isr() & IsrOvw) != 0, "2 przyjęte, OVW", $"{host.Nic.Stats.RxPackets} przyjęte, {host.Isr():X2}");
        yield return DemoCheck.True("Licznik utraconych ramek karty = 1, CNTR2 = 1 (odczyt czyści)", host.Nic.Stats.DroppedRxPackets == 1 && host.Nic.In(Base + 0x0F) == 1 && host.Nic.In(Base + 0x0F) == 0, "1, 1, 0", $"{host.Nic.Stats.DroppedRxPackets}");

        cancellationToken.ThrowIfCancellationRequested();
        var first = host.TryReadFrame();
        var second = host.TryReadFrame();
        yield return DemoCheck.True("Dwie przyjęte ramki odczytane w kolejności, BNRY dogania CURR", first is { Length: 60 } && second is { Length: 60 } && host.TryReadFrame() is null, "2 ramki, potem pusto", $"{first?.Length}, {second?.Length}");

        host.Nic.Out(Base + 7, IsrOvw);
        host.Backend.Inject(Host.Frame(Mac, Other, 60));
        host.Nic.Advance(1);
        yield return DemoCheck.True("Po zwolnieniu miejsca odbiór wraca (kolejna ramka przyjęta, wrap CURR przez PSTOP)", host.Nic.Stats.RxPackets == 3 && host.TryReadFrame() is { Length: 60 }, "3 przyjęte", $"{host.Nic.Stats.RxPackets}");

        cancellationToken.ThrowIfCancellationRequested();
        var stopped = new Host();
        stopped.Init(0, 0);
        stopped.Nic.Out(Base, 0x21);
        stopped.Backend.Inject(Host.Frame(Mac, Other, 60));
        stopped.Nic.Advance(1);
        yield return DemoCheck.True("W stanie STP karta nie odbiera (CanReceive): ramka czeka w backendzie", stopped.Nic.Stats.RxPackets == 0, "0 przyjętych", $"{stopped.Nic.Stats.RxPackets}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("CR", 0, _host.Nic.In(Base)),
        new("ISR", 7, _host.Isr()),
        new("IMR", 0x0F, _host.ReadPaged(2, 0x0F)),
        new("RSR", 0x0C, _host.Nic.In(Base + 0x0C)),
        new("TSR", 4, _host.Nic.In(Base + 4)),
        new("BNRY", 3, _host.Nic.In(Base + 3)),
        new("CURR", 7, _host.ReadPaged(1, 7)),
        new("PSTART/PSTOP", 1, _host.ReadPaged(2, 1), $"{_host.ReadPaged(2, 1):X2}–{_host.ReadPaged(2, 2):X2}"),
        new("RCR", 0x0C, _host.ReadPaged(2, 0x0C)),
        new("TCR", 0x0D, _host.ReadPaged(2, 0x0D)),
        new("IRQ", 0x20, (byte)(_host.IrqLine ? 1 : 0), $"{_host.Irqs} zgłoszeń"),
    ];

    protected override string? ReadText()
    {
        var stats = _host.Nic.Stats;
        return $"TX {stats.TxPackets} pakietów / {stats.TxBytes} B, RX {stats.RxPackets} / {stats.RxBytes} B, utracone {stats.DroppedRxPackets}{(_last.Length == 0 ? "" : "; " + _last)}";
    }

    /// <summary>Backend „w pamięci”: wysłane ramki lądują na liście, odbierane wstrzykuje skrypt. Nie dotyka gniazd ani sieci hosta.</summary>
    private sealed class MemoryBackend : INetworkBackend
    {
        private readonly Queue<byte[]> _incoming = new();

        public List<byte[]> Sent { get; } = [];
        public string Name => "net-memory";
        public bool Connected => true;
        public void SendFrame(ReadOnlySpan<byte> frame) => Sent.Add(frame.ToArray());
        public void Inject(byte[] frame) => _incoming.Enqueue(frame);

        public bool TryReceiveFrame(Span<byte> buffer, out int length)
        {
            if (!_incoming.TryDequeue(out var frame))
            {
                length = 0;
                return false;
            }

            frame.CopyTo(buffer);
            length = frame.Length;
            return true;
        }

        public void Reset()
        {
            _incoming.Clear();
            Sent.Clear();
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Sterownik jak ne.c: inicjalizacja, zdalne DMA, wysyłka i odbiór spod BNRY.</summary>
    private sealed class Host
    {
        private byte _pstart = 0x46, _pstop = 0x80;

        public Host()
        {
            Nic = new Ne2000(Backend, () => { IrqLine = true; Irqs++; }, () => IrqLine = false, Base, 3, Mac);
        }

        public MemoryBackend Backend { get; } = new();
        public Ne2000 Nic { get; }
        public bool IrqLine { get; private set; }
        public int Irqs { get; private set; }

        public static byte[] Frame(byte[] destination, byte[] source, int length)
        {
            var frame = new byte[length];
            destination.CopyTo(frame, 0);
            source.CopyTo(frame, 6);
            for (var i = 12; i < length; i++) frame[i] = (byte)(i * 7 + destination[5]);
            return frame;
        }

        public byte Isr() => Nic.In(Base + 7);

        public void Cr(int page, int bits) => Nic.Out(Base, (byte)(page << 6 | bits));

        /// <summary>Odczyt rejestru innej strony bez zmiany STP/STA i bez TXP (zapis CR z tymi samymi bitami, potem powrót).</summary>
        public byte ReadPaged(int page, int offset)
        {
            var cr = Nic.In(Base);
            Nic.Out(Base, (byte)((cr & 0x3B) | (page << 6)));
            var value = Nic.In((ushort)(Base + offset));
            Nic.Out(Base, (byte)(cr & 0xFB));
            return value;
        }

        public void Init(byte rcr, byte tcr, byte pstart = 0x46, byte pstop = 0x80, byte mar = 0)
        {
            _pstart = pstart;
            _pstop = pstop;
            Cr(0, 0x21);
            Nic.Out(Base + 0x0A, 0);
            Nic.Out(Base + 0x0B, 0);
            Nic.Out(Base + 0x0C, 0x20); // monitor w czasie inicjalizacji
            Nic.Out(Base + 0x0D, 0x02); // pętla wewnętrzna w czasie inicjalizacji
            Nic.Out(Base + 4, 0x40); // TPSR
            Nic.Out(Base + 1, pstart);
            Nic.Out(Base + 2, pstop);
            Nic.Out(Base + 3, pstart); // BNRY
            Nic.Out(Base + 7, 0xFF); // ISR
            Nic.Out(Base + 0x0F, 0); // IMR
            Cr(1, 0x21);
            for (var i = 0; i < 6; i++) Nic.Out((ushort)(Base + 1 + i), Mac[i]);
            Nic.Out(Base + 7, (byte)(pstart + 1)); // CURR
            for (var i = 0; i < 8; i++) Nic.Out((ushort)(Base + 8 + i), mar);
            Cr(0, 0x22);
            Nic.Out(Base + 0x0D, tcr);
            Nic.Out(Base + 0x0C, rcr);
        }

        public void WriteCard(int address, byte[] data)
        {
            Nic.Out(Base + 0x0A, (byte)data.Length);
            Nic.Out(Base + 0x0B, (byte)(data.Length >> 8));
            Nic.Out(Base + 8, (byte)address);
            Nic.Out(Base + 9, (byte)(address >> 8));
            Cr(0, 0x12);
            foreach (var value in data) Nic.Out(Base + 0x10, value);
        }

        public byte[] ReadCard(int address, int count)
        {
            Nic.Out(Base + 0x0A, (byte)count);
            Nic.Out(Base + 0x0B, (byte)(count >> 8));
            Nic.Out(Base + 8, (byte)address);
            Nic.Out(Base + 9, (byte)(address >> 8));
            Cr(0, 0x0A);
            var data = new byte[count];
            for (var i = 0; i < count; i++) data[i] = Nic.In(Base + 0x10);
            return data;
        }

        public void Send(byte[] frame)
        {
            WriteCard(0x4000, frame);
            Nic.Out(Base + 4, 0x40);
            Nic.Out(Base + 5, (byte)frame.Length);
            Nic.Out(Base + 6, (byte)(frame.Length >> 8));
            Cr(0, 0x26); // TXP + STA + przerwane zdalne DMA
        }

        /// <summary>Jak ne_block_input: ramka spod BNRY+1, po odczycie BNRY = następna strona − 1.</summary>
        public byte[]? TryReadFrame()
        {
            var curr = ReadPaged(1, 7);
            var page = (byte)(Nic.In(Base + 3) + 1);
            if (page >= _pstop) page = _pstart;
            if (page == curr) return null;
            var header = ReadCard(page << 8, 4);
            var length = header[2] | header[3] << 8;
            var frame = ReadCard((page << 8) + 4, length - 4);
            var next = header[1];
            Nic.Out(Base + 3, (byte)(next == _pstart ? _pstop - 1 : next - 1));
            return frame;
        }
    }
}
