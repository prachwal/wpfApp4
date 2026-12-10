using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pętla zwrotna UART 8250 (MCR bit 4): wysyłka i odbiór bajtu, DLAB, LSR, IIR z priorytetami, przerwania i linie modemu.
/// Ramka ma czas z dzielnika baud (wpfApp4 modeluje ramkę taktami), więc sprawdzenia po wysłaniu najpierw przesuwają zegar o ramkę.</summary>
public sealed class Uart8250Demo : ChipDemo
{
    private const double BaudClockHz = 1_843_200;
    private const long UartClockHz = 4_772_727;
    private Uart8250 _uart = NewUart();
    private int _irqs;

    public override string Id => "uart8250.loopback";
    public override string Chip => "UART 8250";
    public override string Group => "IBM PC";
    public override string Title => "UART 8250 — pętla zwrotna i przerwania";
    public override string Description => "Wysyła bajt w trybie pętli zwrotnej, sprawdza LSR, IIR z priorytetami i linię IRQ bramkowaną OUT2. Brak FIFO (8250); format ramki z LCR wpływa na czas ramki.";
    public override long ClockHz => UartClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("byte", "Bajt", DemoParameterKind.Number, 0x55, 0, 255),
        new("divisor", "Dzielnik baud", DemoParameterKind.Number, 12, 1, 65535),
        new("loopback", "Pętla zwrotna (MCR4)", DemoParameterKind.Toggle, 1),
        new("irqGate", "OUT2 bramkuje IRQ", DemoParameterKind.Toggle, 1),
        new("send", "Wyślij bajt", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("init", "Init: 9600 8N1 i DLAB", "Dzielnik baud pod portami 0/1 po ustawieniu DLAB, format ramki w LCR, IER i SCR bez zmian.",
            new Dictionary<string, double> { ["divisor"] = 12 }, ["divisor"]),
        new("loop", "Pętla danych i IRQ RDA", "Bajt wysłany w pętli zwrotnej wraca do RBR; LSR pokazuje DR, THRE i TEMT; IRQ RDA zgłaszany przy IER bit 0.",
            new Dictionary<string, double> { ["byte"] = 0x55, ["loopback"] = 1, ["irqGate"] = 1 }, ["byte", "loopback", "send"]),
        new("modem", "Pętla modemu", "Linie MCR (RTS, DTR, OUT1, OUT2) wracają jako CTS, DSR, RI, DCD w MSR; opadające RI ustawia TERI.",
            new Dictionary<string, double> { ["loopback"] = 1 }, ["loopback"]),
        new("iir", "Priorytety IIR i brak FIFO", "IIR zgłasza RDA przed THRE, zmianę CTS i brak FIFO w 8250; odczyt IIR lub RBR kasuje zgłoszenie.",
            new Dictionary<string, double> { ["irqGate"] = 1, ["loopback"] = 0 }, ["irqGate", "loopback"]),
        new("rls", "Błąd linii: przepełnienie i IIR = 06", "Drugi bajt przy niezabranym RBR ustawia OE w LSR; z IER bit 2 IIR = 06 (Receiver Line Status) ma najwyższy priorytet, przed RDA, a odczyt LSR kasuje błąd.",
            new Dictionary<string, double> { ["irqGate"] = 1, ["loopback"] = 0 }, ["irqGate", "loopback"]),
        new("out2", "OUT2 bramkuje IRQ", "Linia IRQ4 działa tylko przy OUT2 = 1 w MCR, nawet gdy RDA jest zgłoszone.",
            new Dictionary<string, double> { ["irqGate"] = 1 }, ["irqGate"]),
    ];

    protected override void OnReset()
    {
        _irqs = 0;
        CreateUart();
        Configure();
    }

    protected override void OnStep(long cycles) => _uart.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "send")
        {
            if (value == 0) return;
            var sent = (byte)Values["byte"];
            _uart.Out(0, sent);
            Settle(_uart, (int)Values["divisor"]);
            var received = _uart.In(0);
            Record("RX", $"RBR = {received:X2}");
            return;
        }
        Configure();
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "init" => InitChecks(cancellationToken),
        "loop" => LoopChecks((byte)values["byte"], cancellationToken),
        "modem" => ModemChecks(cancellationToken),
        "iir" => IirChecks(cancellationToken),
        "rls" => LineStatusChecks(cancellationToken),
        "out2" => Out2Checks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    /// <summary>Uart8250 z zegarem maszyny. Drugi koniec kabla (FarSettings) jest na 9600 bps 8N1, jak domyślny dzielnik 12;
    /// bez tego wpfApp4 przyjmuje domyślne 2400 bps i bajt z pętli RX nie dochodzi w czasie demonstracji.</summary>
    private static Uart8250 NewUart(Action? raiseIrq = null) => new(raiseIrq ?? (static () => { }), UartClockHz) { FarSettings = new SerialLineSettings(9600) };

    /// <summary>Przesuwa zegar UART o dwie ramki (10 bitów każda) w kilku porcjach: Advance zaczyna ramkę na początku porcji, więc jedna porcja by jej nie dokończyła.</summary>
    private static void Settle(Uart8250 uart, int divisor)
    {
        var bitCycles = 16.0 * divisor * UartClockHz / BaudClockHz;
        var total = (long)Math.Ceiling(2 * 10 * bitCycles);
        for (var i = 0; i < 4; i++) uart.Advance(total / 4);
    }

    private static IEnumerable<DemoCheck> InitChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dlabUart = NewUart();
        dlabUart.Out(1, 0x05);
        dlabUart.Out(3, 0x83);
        dlabUart.Out(0, 0x0C); dlabUart.Out(1, 0x00);
        var dll = dlabUart.In(0);
        var dlm = dlabUart.In(1);
        dlabUart.Out(3, 0x03);
        var ierAfterDlab = dlabUart.In(1);
        yield return DemoCheck.True("DLAB: dzielnik pod portami 0/1, IER nietknięty", dll == 0x0C && dlm == 0x00 && ierAfterDlab == 0x05, "DLL=0C, DLM=00, IER=05", $"DLL={dll:X2}, DLM={dlm:X2}, IER={ierAfterDlab:X2}");

        var divisor = dll | (dlm << 8);
        var baud = BaudClockHz / (16.0 * divisor);
        yield return DemoCheck.Within("Dzielnik 12 daje 9600 bps (1,8432 MHz / 16 / dzielnik)", 9600, baud, 0.5, "bps");

        var format = NewUart();
        format.Out(3, 0x03);
        var format8N1 = format.In(3);
        format.Out(3, 0x1B);
        var format8E1 = format.In(3);
        yield return DemoCheck.True("LCR: zapis i odczyt formatu 8N1 i 8E1", format8N1 == 0x03 && format8E1 == 0x1B, "8N1=03, 8E1=1B", $"8N1={format8N1:X2}, 8E1={format8E1:X2}");

        var ier = NewUart();
        ier.Out(1, 0xFF);
        var ierMasked = ier.In(1);
        yield return DemoCheck.True("IER: bity 4–7 zawsze 0", ierMasked == 0x0F, "0x0F", $"0x{ierMasked:X2}");

        var scratch = NewUart();
        scratch.Out(7, 0xA5);
        var scratchBack = scratch.In(7);
        yield return DemoCheck.True("Rejestr SCR: zapis i odczyt", scratchBack == 0xA5, "A5", $"{scratchBack:X2}");

        var reset = NewUart();
        var resetLsr = reset.In(5);
        var resetIir = reset.In(2);
        yield return DemoCheck.True("Stan po resecie: LSR=0x60, IIR=0x01", resetLsr == 0x60 && resetIir == 0x01, "LSR=60, IIR=01", $"LSR={resetLsr:X2}, IIR={resetIir:X2}");
    }

    private static IEnumerable<DemoCheck> LoopChecks(byte sentBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sent = new List<byte>();
        var loop = NewUart();
        loop.FarReceived += b => sent.Add(b.Value);
        loop.Out(4, 0x10);
        loop.Out(0, sentBytes);
        Settle(loop, 12);
        var lsrAfterSend = loop.In(5);
        var echoed = loop.In(0);
        yield return DemoCheck.True("Pętla zwrotna: bajt wraca do RBR, nie trafia na wyjście", echoed == sentBytes && sent.Count == 0, $"RBR={sentBytes:X2}, brak wysyłki", $"RBR={echoed:X2}, wysłano={sent.Count}");
        yield return DemoCheck.True("LSR po wysłaniu: DR, THRE i TEMT ustawione, błędów brak", lsrAfterSend == 0x61, "0x61", $"0x{lsrAfterSend:X2}");

        var lsrAfterRead = loop.In(5);
        yield return DemoCheck.True("DR kasowany odczytem RBR", (lsrAfterRead & 0x01) == 0 && lsrAfterRead == 0x60, "LSR=0x60", $"0x{lsrAfterRead:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var rdaIrqs = 0;
        var rda = NewUart(() => rdaIrqs++);
        rda.Out(4, 0x08);
        rda.Out(1, 0x01);
        rda.TrySendToComputer(0x42);
        Settle(rda, 12);
        var rdaIir = rda.In(2);
        var rdaIrqAfterReceive = rdaIrqs;
        rda.In(0);
        var rdaIirAfterRead = rda.In(2);
        yield return DemoCheck.True("RDA: IIR=04 i jedno IRQ, po odczycie RBR IIR=01", rdaIir == 0x04 && rdaIrqAfterReceive == 1 && rdaIirAfterRead == 0x01, "IIR=04, IRQ=1, potem IIR=01", $"IIR={rdaIir:X2}, IRQ={rdaIrqAfterReceive}, potem IIR={rdaIirAfterRead:X2}");

        var loopIrq = 0;
        var loopRda = NewUart(() => loopIrq++);
        loopRda.Out(4, 0x18);
        loopRda.Out(1, 0x01);
        loopRda.Out(0, sentBytes);
        Settle(loopRda, 12);
        var loopIir = loopRda.In(2);
        yield return DemoCheck.True("Pętla zwrotna zgłasza przerwanie RDA", loopIrq == 1 && loopIir == 0x04, "IRQ=1, IIR=04", $"IRQ={loopIrq}, IIR={loopIir:X2}");
    }

    private static IEnumerable<DemoCheck> ModemChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var modem = NewUart();
        modem.Out(4, 0x13);
        var msrFirst = modem.In(6);
        var msrSecond = modem.In(6);
        yield return DemoCheck.True("Pętla modemu: RTS→CTS, DTR→DSR (MSR 0x33, potem 0x30)", msrFirst == 0x33 && msrSecond == 0x30, "33, potem 30", $"{msrFirst:X2}, potem {msrSecond:X2}");

        modem.Out(4, 0x1C);
        var msrOut = modem.In(6);
        yield return DemoCheck.True("Pętla modemu: OUT1→RI, OUT2→DCD (bity 6–7)", (msrOut & 0xF0) == 0xC0, "bity 6–7 = 11", $"0x{msrOut & 0xF0:X2}");

        var teri = NewUart();
        teri.Out(4, 0x14);
        teri.In(6);
        teri.Out(4, 0x10);
        var msrTrailing = teri.In(6);
        yield return DemoCheck.True("TERI: opadające zbocze RI (koniec dzwonienia) ustawia bit 2", (msrTrailing & 0x04) != 0, "bit 2 = 1", $"MSR=0x{msrTrailing:X2}");
    }

    private static IEnumerable<DemoCheck> IirChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var noFifo = NewUart();
        noFifo.Out(2, 0xC7);
        var iirNoFifo = noFifo.In(2);
        yield return DemoCheck.True("Brak FIFO: IIR bity 7–6 = 00, zapis pod port 2 bez efektu", (iirNoFifo & 0xC0) == 0 && iirNoFifo == 0x01, "IIR=01", $"IIR={iirNoFifo:X2}");

        var priority = NewUart();
        priority.Out(4, 0x08);
        priority.Out(1, 0x03);
        priority.TrySendToComputer(0x42);
        Settle(priority, 12);
        var iirRx = priority.In(2);
        priority.In(0);
        var iirThre = priority.In(2);
        var iirNone = priority.In(2);
        yield return DemoCheck.True("Priorytet IIR: RDA (04) przed THRE (02), potem 01", iirRx == 0x04 && iirThre == 0x02 && iirNone == 0x01, "04, 02, 01", $"{iirRx:X2}, {iirThre:X2}, {iirNone:X2}");

        var modemIrq = NewUart();
        modemIrq.Out(4, 0x08);
        modemIrq.Out(1, 0x08);
        modemIrq.In(6);
        modemIrq.SetDeviceLines(new SerialDeviceLines(Cts: true, Dsr: false, Dcd: false, Ri: false));
        var iirModem = modemIrq.In(2);
        modemIrq.In(6);
        var iirModemCleared = modemIrq.In(2);
        yield return DemoCheck.True("IIR: zmiana CTS daje 00, odczyt MSR kasuje", iirModem == 0x00 && iirModemCleared == 0x01, "00, potem 01", $"{iirModem:X2}, potem {iirModemCleared:X2}");

        var thre = 0;
        var threUart = NewUart(() => thre++);
        threUart.Out(4, 0x08);
        threUart.Out(1, 0x02);
        var iirThreFirst = threUart.In(2);
        var iirThreSecond = threUart.In(2);
        yield return DemoCheck.True("THRE: IER bit 1 zgłasza IIR=02, odczyt IIR kasuje", iirThreFirst == 0x02 && iirThreSecond == 0x01 && thre == 1, "02, potem 01, IRQ=1", $"{iirThreFirst:X2}, potem {iirThreSecond:X2}, IRQ={thre}");
    }

    private static IEnumerable<DemoCheck> LineStatusChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uart = NewUart();
        uart.Out(3, 0x83); uart.Out(0, 12); uart.Out(1, 0); uart.Out(3, 0x03); // 9600 8N1, jak nadawca
        uart.Out(4, 0x08);
        uart.Out(1, 0x05); // RDA + Receiver Line Status
        uart.TrySendToComputer(0x11);
        Settle(uart, 12);
        var iirData = uart.In(2);
        uart.TrySendToComputer(0x22); // RBR nie zabrany: nowy znak ginie, stary zostaje
        Settle(uart, 12);
        var iirError = uart.In(2);
        var lsr = uart.In(5);
        var iirAfterLsr = uart.In(2);
        var kept = uart.In(0);
        yield return DemoCheck.True("RDA przed błędem: IIR = 04", iirData == 0x04, "04", $"{iirData:X2}");
        yield return DemoCheck.True("Przepełnienie: IIR = 06 (RLS ma pierwszeństwo przed RDA), LSR = DR + OE", iirError == 0x06 && (lsr & 0x03) == 0x03, "IIR=06, LSR bity 0–1 = 11", $"IIR={iirError:X2}, LSR={lsr:X2}");
        yield return DemoCheck.True("Odczyt LSR kasuje OE; IIR wraca do RDA (04), w RBR zostaje stary znak 11h", iirAfterLsr == 0x04 && kept == 0x11, "IIR=04, RBR=11", $"IIR={iirAfterLsr:X2}, RBR={kept:X2}");
    }

    private static IEnumerable<DemoCheck> Out2Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gated = 0;
        var gate = NewUart(() => gated++);
        gate.Out(1, 0x01);
        gate.TrySendToComputer(0x01);
        Settle(gate, 12);
        var gatedBefore = gated;
        gate.Out(4, 0x08);
        yield return DemoCheck.True("OUT2 bramkuje linię IRQ", gatedBefore == 0 && gated == 1, "bez OUT2 brak IRQ, po OUT2 IRQ", $"przed={gatedBefore}, po={gated}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("IER", 1, _uart.In(1)),
        new("LCR", 3, _uart.In(3)),
        new("MCR", 4, _uart.In(4)),
        new("SCR", 7, _uart.In(7))
    ];

    private void CreateUart()
    {
        _uart = NewUart(() => { _irqs++; Record("IRQ", $"IRQ4 zgłoszony (łącznie {_irqs})"); });
        _uart.FarReceived += b => Record("TX", $"wysłano {b.Value:X2}");
    }

    private void Configure()
    {
        var values = Values;
        var divisor = (ushort)values["divisor"];
        _uart.Out(3, 0x83);
        _uart.Out(0, (byte)divisor);
        _uart.Out(1, (byte)(divisor >> 8));
        _uart.Out(3, 0x03);
        _uart.Out(1, 0x01);
        _uart.Out(4, (byte)((values["loopback"] != 0 ? 0x10 : 0) | (values["irqGate"] != 0 ? 0x08 : 0)));
    }
}
