using System.Globalization;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// CIA 8520 z Amigi (<see cref="AmigaCia8520"/>, nakładka na rdzeń 6526). Dwa układy jak w komputerze: CIA-A (PA0 = OVL nakładki ROM, TOD liczy ramki, port szeregowy klawiatury)
/// i CIA-B (PB = linie sterowania napędem, FLAG = impuls indeksu dysku). Różnice względem 6526: TOD jest 24-bitowym licznikiem binarnym (nie BCD), zatrzymuje się po zapisie
/// starszych bajtów do zapisu najmłodszego, a zapis starszego bajtu licznika w trybie one-shot go uruchamia. Zegar E = 709 379 Hz (PAL).
/// </summary>
public sealed class AmigaCia8520Demo : ChipDemo
{
    private const int ClockE = 709_379;
    private const byte IcrTimerA = 0x01, IcrTimerB = 0x02, IcrAlarm = 0x04, IcrSerial = 0x08, IcrFlag = 0x10;

    private Rig _rig = new();
    private string _lastKey = "";

    public override string Id => "amiga.cia8520";
    public override string Chip => "CIA 8520";
    public override string Group => "Amiga";
    public override string Title => "CIA 8520 — OVL, napęd, FLAG, TOD 24-bitowy, timery i klawiatura";
    public override string Description => "Dwa 8520 jak w Amidze. CIA-A: bit PA0 przełącza nakładkę ROM (OVL), TOD liczy ramki w 24-bitowym kodzie binarnym, wejście szeregowe odbiera klawiaturę. CIA-B: PB to linie napędu, FLAG to impuls indeksu. Skrypt sprawdza też timery A/B i zatrzymywanie TOD przy zapisie.";
    public override long ClockHz => ClockE;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("ovl", "CIA-A PA0 (OVL): nakładka ROM", DemoParameterKind.Toggle, 1),
        new("drive", "CIA-B PRB: linie napędu", DemoParameterKind.Number, 0xF9, 0, 255),
        new("latch", "Timer A (CIA-A): zatrzask", DemoParameterKind.Number, 100, 1, 255),
        new("start", "Uruchom timer A (ciągły)", DemoParameterKind.Action, 0),
        new("index", "CIA-B FLAG: impuls indeksu", DemoParameterKind.Action, 0),
        new("tod", "CIA-A TOD: impuls ramki", DemoParameterKind.Action, 0),
        new("key", "Klawiatura: wyślij bajt (SP/CNT)", DemoParameterKind.Action, 0),
        new("data", "Bajt klawiatury", DemoParameterKind.Number, 0x45, 0, 255),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("overlay", "Nakładka ROM (OVL na PA0)", "Po resecie OVL = 1 (ROM pod adresem 0). Zapis DDRA i PRA z zerem na PA0 wyłącza nakładkę; jedynka ją przywraca; PA0 jako wejście czyta poziom zewnętrzny.", ParameterKeys: ["ovl"]),
        new("drive", "Linie napędu na CIA-B PB", "Piny PB są wyjściem z PRB tam, gdzie DDRB = 1, a wejściem poza tym; każda zmiana zgłasza stan pinów (select, motor, kierunek).", ParameterKeys: ["drive"]),
        new("flag", "FLAG: impuls indeksu", "Opadające zbocze na FLAG ustawia bit 4 ICR; z maską podnosi IRQ; odczyt ICR zwraca 0x90, zeruje flagi i opuszcza IRQ; narastające zbocze nie robi nic.", ParameterKeys: ["index"]),
        new("tod", "TOD: 24-bitowy licznik binarny", "Licznik zlicza impulsy w kodzie binarnym i zawija się po 0xFFFFFF; alarm ustawia bit 2 ICR; odczyt zatrzaskuje wartość od starszego bajtu; zapis starszych bajtów zatrzymuje licznik do zapisu młodszego.", ParameterKeys: ["tod"]),
        new("timers", "Timery A i B", "Timer A zgłasza niedomiar co zatrzask+1 taktów E; one-shot zatrzymuje się po niedomiarze; timer B potrafi liczyć niedomiary timera A.", ParameterKeys: ["latch", "start"]),
        new("serial", "Port szeregowy klawiatury", "Osiem impulsów CNT składa bajt w SDR (najstarszy bit pierwszy) i ustawia bit 3 ICR; zwolnienie trybu wyjścia (CRA bit 6 → 0) jest potwierdzeniem klawisza.", ParameterKeys: ["key", "data"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _rig.CiaA.IrqChanged = high => Record("CIA-A", high ? "IRQ aktywne" : "IRQ nieaktywne");
        _rig.CiaB.IrqChanged = high => Record("CIA-B", high ? "IRQ aktywne" : "IRQ nieaktywne");
        _rig.CiaA.SerialOutputEnded = () => Record("CIA-A", "potwierdzenie klawisza (CRA bit 6 → 0)");
        _rig.CiaB.PortBPinsChanged = pins => Record("CIA-B", $"piny PB = {pins:X2}");
        _rig.CiaA.PortAPinsChanged = pins => Record("CIA-A", $"piny PA = {pins:X2}, OVL {((pins & 1) != 0 ? "wł." : "wył.")}");
        _lastKey = "";
        _rig.CiaA.Reset();
        _rig.CiaB.Reset();
        Configure();
    }

    protected override void OnStep(long cycles)
    {
        for (var remaining = cycles; remaining > 0;)
        {
            var chunk = (int)Math.Min(remaining, 1024);
            _rig.CiaA.AdvanceEClock(chunk);
            _rig.CiaB.AdvanceEClock(chunk);
            remaining -= chunk;
        }
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "ovl":
                _rig.CiaA.WriteRegister(2, 0x01);
                _rig.CiaA.WriteRegister(0, (byte)(value != 0 ? 0x01 : 0x00));
                break;
            case "drive":
                _rig.CiaB.WriteRegister(3, 0xFF);
                _rig.CiaB.WriteRegister(1, (byte)(int)value);
                break;
            case "latch":
                _rig.CiaA.WriteRegister(4, (byte)(int)value);
                _rig.CiaA.WriteRegister(5, 0);
                break;
            case "start" when value != 0:
                _rig.CiaA.WriteRegister(13, 0x81);
                _rig.CiaA.WriteRegister(14, 0x11);
                Record("CIA-A", "timer A: załadowany i uruchomiony");
                break;
            case "index" when value != 0:
                _rig.CiaB.SetFlag(false);
                _rig.CiaB.SetFlag(true);
                Record("CIA-B", "impuls indeksu na FLAG");
                break;
            case "tod" when value != 0:
                _rig.CiaA.ClockTod();
                break;
            case "key" when value != 0:
                _lastKey = $"{(int)Values["data"]:X2}";
                _rig.CiaA.ReceiveSerial((byte)(int)Values["data"]);
                Record("CIA-A", $"klawiatura wysłała {_lastKey}");
                break;
        }
    }

    private void Configure()
    {
        var values = Values;
        _rig.CiaA.WriteRegister(2, 0x01);
        _rig.CiaA.WriteRegister(0, (byte)(values["ovl"] != 0 ? 0x01 : 0x00));
        _rig.CiaB.WriteRegister(3, 0xFF);
        _rig.CiaB.WriteRegister(1, (byte)(int)values["drive"]);
        _rig.CiaA.WriteRegister(4, (byte)(int)values["latch"]);
        _rig.CiaA.WriteRegister(5, 0);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "overlay" => OverlayChecks(),
        "drive" => DriveChecks(),
        "flag" => FlagChecks(),
        "tod" => TodChecks(),
        "timers" => TimerChecks(),
        "serial" => SerialChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static AmigaCia8520 NewCia()
    {
        var cia = new AmigaCia8520();
        cia.Reset();
        return cia;
    }

    private static IEnumerable<DemoCheck> OverlayChecks()
    {
        var cia = NewCia();
        yield return DemoCheck.True("Po resecie nakładka ROM włączona (PA0 = 1)", cia.OverlayEnabled, "OVL = 1", $"OVL = {cia.OverlayEnabled}");
        cia.WriteRegister(2, 0x03);
        cia.WriteRegister(0, 0x02);
        yield return DemoCheck.True("DDRA = 03, PRA = 02: PA0 = 0, nakładka wyłączona", !cia.OverlayEnabled, "OVL = 0", $"OVL = {cia.OverlayEnabled}");
        cia.WriteRegister(0, 0x03);
        yield return DemoCheck.True("PRA = 03: nakładka znów włączona", cia.OverlayEnabled, "OVL = 1", $"OVL = {cia.OverlayEnabled}");
        var changes = new List<byte>();
        cia.PortAPinsChanged = pins => changes.Add(pins);
        cia.WriteRegister(0, 0x00);
        yield return DemoCheck.Equal("Zmiana PRA zgłasza stan pinów PA", 1, changes.Count);
        cia.WriteRegister(2, 0x00);
        cia.SetInputs(0x01, 0xFF);
        yield return DemoCheck.True("PA0 jako wejście czyta poziom zewnętrzny (1) i włącza nakładkę", cia.OverlayEnabled, "OVL = 1", $"OVL = {cia.OverlayEnabled}");
    }

    private static IEnumerable<DemoCheck> DriveChecks()
    {
        var cia = NewCia();
        var seen = new List<byte>();
        cia.PortBPinsChanged = pins => seen.Add(pins);
        cia.WriteRegister(3, 0xFF);
        cia.WriteRegister(1, 0x78);
        yield return DemoCheck.Equal("DDRB = FF: piny PB = PRB (select + motor)", (byte)0x78, cia.PortBPins);
        yield return DemoCheck.True("Zapis PRB zgłasza stan pinów", seen.Count > 0 && seen[^1] == 0x78, "ostatnie zgłoszenie = 78", seen.Count > 0 ? $"{seen[^1]:X2}" : "brak");
        cia.WriteRegister(3, 0x0F);
        cia.SetInputs(0xFF, 0xA0);
        yield return DemoCheck.Equal("DDRB = 0F: górne bity z wejścia (A0), dolne z PRB (08)", (byte)0xA8, cia.PortBPins);
        cia.WriteRegister(1, 0x05);
        yield return DemoCheck.Equal("Zapis PRB zmienia tylko bity wyjściowe", (byte)0xA5, cia.PortBPins);
        yield return DemoCheck.Equal("Odczyt PRB zwraca piny", (byte)0xA5, cia.ReadRegister(1));
        cia.WriteRegister(3, 0x00);
        yield return DemoCheck.Equal("DDRB = 00: wszystkie piny z wejścia", (byte)0xA0, cia.PortBPins);
    }

    private static IEnumerable<DemoCheck> FlagChecks()
    {
        var cia = NewCia();
        var irq = new List<bool>();
        cia.IrqChanged = high => irq.Add(high);
        cia.WriteRegister(13, 0x90);
        cia.SetFlag(true);
        yield return DemoCheck.True("Narastające zbocze FLAG nie zgłasza przerwania", !cia.IrqAsserted && (cia.Capture().IcrFlags & IcrFlag) == 0, "brak flagi", $"ICR = {cia.Capture().IcrFlags:X2}");
        cia.SetFlag(false);
        yield return DemoCheck.True("Opadające zbocze FLAG ustawia bit 4 ICR i IRQ (z maską)", cia.IrqAsserted && (cia.Capture().IcrFlags & IcrFlag) != 0, "flaga + IRQ", $"ICR = {cia.Capture().IcrFlags:X2}, IRQ = {cia.IrqAsserted}");
        yield return DemoCheck.Equal("Odczyt ICR zwraca 90 (IR + FLAG)", (byte)0x90, cia.ReadRegister(13));
        yield return DemoCheck.True("Odczyt ICR zeruje flagi i opuszcza IRQ", !cia.IrqAsserted && cia.Capture().IcrFlags == 0, "brak flag, IRQ = 0", $"ICR = {cia.Capture().IcrFlags:X2}, IRQ = {cia.IrqAsserted}");
        yield return DemoCheck.Equal("Zmiany linii IRQ zgłoszone callbackiem (góra, dół)", "True,False", string.Join(',', irq));

        var masked = NewCia();
        masked.SetFlag(false);
        yield return DemoCheck.True("Bez maski flaga jest ustawiona, ale IRQ = 0", !masked.IrqAsserted && (masked.Capture().IcrFlags & IcrFlag) != 0, "flaga bez IRQ", $"ICR = {masked.Capture().IcrFlags:X2}, IRQ = {masked.IrqAsserted}");
    }

    private static IEnumerable<DemoCheck> TodChecks()
    {
        var cia = NewCia();
        cia.WriteRegister(10, 0x00); cia.WriteRegister(9, 0xFF); cia.WriteRegister(8, 0xFE);
        cia.ClockTod();
        yield return DemoCheck.Equal("Licznik binarny: 0x00FFFE + 1 = 0x00FFFF (w BCD byłoby inaczej)", 0x00FFFFu, cia.Capture().Tod);
        cia.ClockTod();
        yield return DemoCheck.Equal("Przeniesienie między bajtami: 0x010000", 0x010000u, cia.Capture().Tod);

        var wrap = NewCia();
        wrap.WriteRegister(10, 0xFF); wrap.WriteRegister(9, 0xFF); wrap.WriteRegister(8, 0xFF);
        wrap.ClockTod();
        yield return DemoCheck.Equal("Zawinięcie po 0xFFFFFF do zera", 0u, wrap.Capture().Tod);

        var alarm = NewCia();
        alarm.WriteRegister(15, 0x80);
        alarm.WriteRegister(10, 0x00); alarm.WriteRegister(9, 0x00); alarm.WriteRegister(8, 0x03);
        alarm.WriteRegister(15, 0x00);
        alarm.WriteRegister(13, 0x84);
        alarm.WriteRegister(10, 0x00); alarm.WriteRegister(9, 0x00); alarm.WriteRegister(8, 0x01);
        alarm.ClockTod();
        var beforeAlarm = alarm.IrqAsserted;
        alarm.ClockTod();
        yield return DemoCheck.True("Alarm: bit 2 ICR przy TOD = alarm (0x03), nie wcześniej", !beforeAlarm && alarm.IrqAsserted && (alarm.Capture().IcrFlags & IcrAlarm) != 0, "flaga dopiero po osiągnięciu", $"przed = {beforeAlarm}, po = {alarm.IrqAsserted}");

        var latch = NewCia();
        latch.WriteRegister(10, 0x00); latch.WriteRegister(9, 0x01); latch.WriteRegister(8, 0x00);
        _ = latch.ReadRegister(10);
        latch.ClockTod(); latch.ClockTod();
        var latched = latch.ReadRegister(9) << 8 | latch.ReadRegister(8);
        var live = latch.ReadRegister(9) << 8 | latch.ReadRegister(8);
        yield return DemoCheck.True("Odczyt starszego bajtu zatrzaskuje wartość do odczytu młodszego, potem licznik jest znów na żywo", latched == 0x0100 && live == 0x0102, "0100, potem 0102", $"{latched:X4}, {live:X4}");

        var stop = NewCia();
        stop.WriteRegister(10, 0x00); stop.WriteRegister(9, 0x01);
        stop.ClockTod();
        var stopped = stop.Capture().Tod;
        stop.WriteRegister(8, 0xFF);
        stop.ClockTod();
        yield return DemoCheck.True("Zapis starszych bajtów zatrzymuje TOD, zapis młodszego go uruchamia", stopped == 0x000100u && stop.Capture().Tod == 0x000200u, "0100 stoi, po zapisie młodszego 0200", $"{stopped:X6}, {stop.Capture().Tod:X6}");
    }

    private static IEnumerable<DemoCheck> TimerChecks()
    {
        var cia = NewCia();
        cia.WriteRegister(4, 5); cia.WriteRegister(5, 0);
        cia.WriteRegister(14, 0x11);
        var underflows = new List<int>();
        for (var tick = 1; tick <= 40; tick++)
        {
            cia.AdvanceEClock(1);
            if ((cia.Capture().IcrFlags & IcrTimerA) != 0) { underflows.Add(tick); _ = cia.ReadRegister(13); }
        }
        yield return DemoCheck.True("Timer A ciągły: niedomiar co zatrzask + 1 = 6 taktów E", underflows.Count >= 6 && underflows.Zip(underflows.Skip(1), static (a, b) => b - a).All(static d => d == 6), "odstęp 6", string.Join(',', underflows.Take(6)));

        var shot = NewCia();
        shot.WriteRegister(4, 3); shot.WriteRegister(5, 0);
        shot.WriteRegister(14, 0x19);
        shot.AdvanceEClock(10);
        yield return DemoCheck.True("One-shot: jeden niedomiar i START opada", (shot.Capture().IcrFlags & IcrTimerA) != 0 && (shot.ReadRegister(14) & 1) == 0, "flaga A, CRA bit 0 = 0", $"ICR = {shot.Capture().IcrFlags:X2}, CRA = {shot.Capture().Cra:X2}");

        var chain = NewCia();
        chain.WriteRegister(4, 1); chain.WriteRegister(5, 0);
        chain.WriteRegister(6, 2); chain.WriteRegister(7, 0);
        chain.WriteRegister(15, 0x51);
        chain.WriteRegister(14, 0x11);
        chain.AdvanceEClock(2);
        var afterOne = chain.Capture().IcrFlags & IcrTimerB;
        chain.AdvanceEClock(2);
        chain.AdvanceEClock(6);
        yield return DemoCheck.True("Timer B liczy niedomiary timera A (CRB bity 5–6 = 10)", afterOne == 0 && (chain.Capture().IcrFlags & IcrTimerB) != 0, "B po kilku niedomiarach A", $"po 1: {afterOne:X2}, po 10 taktach: {chain.Capture().IcrFlags:X2}");

        var irq = NewCia();
        irq.WriteRegister(13, 0x81);
        irq.WriteRegister(4, 1); irq.WriteRegister(5, 0);
        irq.WriteRegister(14, 0x11);
        irq.AdvanceEClock(4);
        yield return DemoCheck.True("Niedomiar z maską podnosi IRQ, odczyt ICR (81) go opuszcza", irq.IrqAsserted && irq.ReadRegister(13) == 0x81 && !irq.IrqAsserted, "IRQ, ICR = 81, potem 0", $"IRQ = {irq.IrqAsserted}");
    }

    private static IEnumerable<DemoCheck> SerialChecks()
    {
        var cia = NewCia();
        cia.WriteRegister(13, 0x88);
        cia.ReceiveSerial(0xA5);
        yield return DemoCheck.Equal("Osiem impulsów CNT składa bajt w SDR (MSB pierwszy)", (byte)0xA5, cia.ReadRegister(12));
        yield return DemoCheck.True("Bajt ustawia bit 3 ICR i IRQ", cia.IrqAsserted && (cia.Capture().IcrFlags & IcrSerial) != 0, "bit 3 + IRQ", $"ICR = {cia.Capture().IcrFlags:X2}");

        var ack = 0;
        cia.SerialOutputEnded = () => ack++;
        cia.WriteRegister(14, 0x40);
        yield return DemoCheck.Equal("Wejście w tryb wyjścia (CRA bit 6 = 1) nie jest potwierdzeniem", 0, ack);
        cia.WriteRegister(14, 0x00);
        yield return DemoCheck.Equal("Zwolnienie trybu wyjścia (bit 6 → 0) potwierdza klawisz", 1, ack);

        var partial = NewCia();
        for (var bit = 0; bit < 7; bit++) partial.ReceiveSerialBit(true);
        yield return DemoCheck.True("Siedem impulsów to jeszcze nie bajt (brak bitu 3 ICR)", (partial.Capture().IcrFlags & IcrSerial) == 0, "brak flagi", $"ICR = {partial.Capture().IcrFlags:X2}");
        partial.ReceiveSerialBit(false);
        yield return DemoCheck.True("Ósmy impuls domyka bajt 0xFE", (partial.Capture().IcrFlags & IcrSerial) != 0 && partial.ReadRegister(12) == 0xFE, "flaga i SDR = FE", $"ICR = {partial.Capture().IcrFlags:X2}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var a = _rig.CiaA.Capture();
        var b = _rig.CiaB.Capture();
        return
        [
            new("A.PRA", 0, a.Pra, $"OVL {(_rig.CiaA.OverlayEnabled ? "wł." : "wył.")}"),
            new("A.DDRA", 2, a.Ddra),
            new("A.TA lo", 4, (byte)a.TimerA),
            new("A.TA hi", 5, (byte)(a.TimerA >> 8)),
            new("A.TOD lo", 8, (byte)a.Tod),
            new("A.TOD mid", 9, (byte)(a.Tod >> 8)),
            new("A.TOD hi", 10, (byte)(a.Tod >> 16)),
            new("A.SDR", 12, a.Shift),
            new("A.ICR", 13, a.IcrFlags, IcrText(a.IcrFlags)),
            new("A.IMR", 13, a.IcrMask, IcrText(a.IcrMask)),
            new("A.CRA", 14, a.Cra),
            new("B.PRB", 1, b.Prb, $"piny {_rig.CiaB.PortBPins:X2}"),
            new("B.DDRB", 3, b.Ddrb),
            new("B.ICR", 13, b.IcrFlags, IcrText(b.IcrFlags)),
        ];
    }

    private static string IcrText(byte flags) => string.Join(' ', new[] { (flags & IcrTimerA) != 0 ? "TA" : null, (flags & IcrTimerB) != 0 ? "TB" : null, (flags & IcrAlarm) != 0 ? "ALRM" : null, (flags & IcrSerial) != 0 ? "SP" : null, (flags & IcrFlag) != 0 ? "FLAG" : null }.OfType<string>());

    protected override string? ReadText() => $"TOD {_rig.CiaA.Capture().Tod.ToString("X6", CultureInfo.InvariantCulture)}; klawiatura: {(_lastKey.Length == 0 ? "—" : _lastKey)}; IRQ A={_rig.CiaA.IrqAsserted}, B={_rig.CiaB.IrqAsserted}";

    private sealed class Rig
    {
        public AmigaCia8520 CiaA { get; } = new();
        public AmigaCia8520 CiaB { get; } = new();
    }
}
