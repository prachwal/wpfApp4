using WpfApp4.Emu.Machines.SinclairQl;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// ZX8302 z Sinclair QL na prawdziwej klasie <see cref="Zx8302Peripheral"/> (rejestry od 0x18000):
/// zegar czasu rzeczywistego (cztery bajty, big-endian, +1 co sekundę 7,5 MHz), rejestr przerwań PC_INTR (źródła 0–4, maska w bitach 5–7,
/// zapis jedynki kasuje źródło, przerwanie ramki co 150 000 cykli), nadajnik szeregowy z kolejką 20 bajtów i dwoma kanałami,
/// dwa napędy Microdrive (wybór zegarowany przez PC_MCTRL, strumień bajtów co 300 cykli, szczelina sektora, flaga RXRD, zapis, ochrona)
/// oraz łącze z mikrokontrolerem IPC (polecenia 4-bitowe, odpowiedzi bit po bicie, kolejki kanałów SER1/SER2).
/// Model jest uproszczony i demo to mówi: zapis do zegara (SDATE) jest ignorowany, napędów jest dwa zamiast ośmiu,
/// a odczyt PC_INTR zwraca sumę (oczekujące | maska) zamiast samych oczekujących.
/// </summary>
public sealed class Zx8302Demo : ChipDemo
{
    private const uint Base = Zx8302Peripheral.BaseAddress;
    private static readonly string[] SourceNames = ["GAP (szczelina)", "interfejs (bajt gotowy)", "nadajnik", "ramka", "zewnętrzne"];
    private static readonly byte[] Pattern = BuildPattern();

    private Rig _rig = new();
    private byte _tctrl;

    public override string Id => "ql.zx8302";
    public override string Chip => "ZX8302";
    public override string Group => "Sinclair QL";
    public override string Title => "ZX8302 — zegar, przerwania, Microdrive i łącze IPC";
    public override string Description => "Układ peryferyjny Sinclair QL: zegar sekundowy RTC, rejestr przerwań PC_INTR z maską i kasowaniem jedynką, nadajnik szeregowy z kolejką, dwa napędy Microdrive (strumień bajtów, szczelina, zapis, ochrona) i łącze 4-bitowe do IPC. Zapis do zegara i napędy 3–8 nie są modelowane.";
    public override long ClockHz => SinclairQlProfile.CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("seconds", "Początkowy stan zegara", DemoParameterKind.Number, 0, 0, 1_000_000, 1, "s"),
        new("advance", "Czas do przesunięcia", DemoParameterKind.Number, 100, 1, 5000, 1, "ms"),
        new("run", "Przesuń czas", DemoParameterKind.Action, 0),
        new("source", "Źródło przerwania", DemoParameterKind.Choice, 0, 0, 4, Choices: SourceNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("mask", "Maska (bity 5–7 PC_INTR)", DemoParameterKind.Number, 0, 0, 7),
        new("signal", "Zgłoś źródło", DemoParameterKind.Action, 0),
        new("setmask", "Zapisz maskę", DemoParameterKind.Action, 0),
        new("clearsrc", "Skasuj źródło (zapis jedynki)", DemoParameterKind.Action, 0),
        new("drive", "Napęd", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "MDV1"), new(1, "MDV2")]),
        new("insert", "Włóż kasetę", DemoParameterKind.Action, 0),
        new("eject", "Wyjmij kasetę", DemoParameterKind.Action, 0),
        new("protect", "Ochrona przed zapisem", DemoParameterKind.Toggle, 0),
        new("select", "Wybierz napęd (PC_MCTRL)", DemoParameterKind.Action, 0),
        new("motor", "Tryb Microdrive (PC_TCTRL)", DemoParameterKind.Toggle, 0),
        new("baud", "Szybkość nadajnika", DemoParameterKind.Choice, 6, 0, 7, Choices: [new(0, "75"), new(1, "300"), new(2, "600"), new(3, "1200"), new(4, "2400"), new(5, "4800"), new(6, "9600"), new(7, "19200")]),
        new("txbyte", "Bajt do nadania", DemoParameterKind.Number, 0x41, 0, 255),
        new("send", "Zapisz bajt do nadajnika", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("rtc", "Zegar RTC", "Cztery bajty big-endian od 0x18000, tyknięcie co 7 500 000 cykli, kilka sekund w jednym kroku.",
            ParameterKeys: ["seconds", "advance", "run"]),
        new("interrupts", "Przerwania PC_INTR", "Przerwanie ramki co 150 000 cykli, kasowanie zapisem jedynki, maska bitów 5–7 dla źródeł 0–2, źródła 3 i 4 zawsze włączone.",
            ParameterKeys: ["advance", "run", "source", "mask", "signal", "setmask", "clearsrc"]),
        new("microdrive", "Microdrive", "Wybór napędu zegarowany PC_MCTRL, strumień co 300 cykli, flaga RXRD, szczelina sektora, zapis, ochrona i wyjęcie kasety.",
            ParameterKeys: ["advance", "run", "drive", "insert", "eject", "protect", "select", "motor"]),
        new("serial", "Nadajnik szeregowy", "Szybkość z bitów 0–2 PC_TCTRL, czas ramki 11 bitów, kolejka 20 bajtów i zgłoszenie przerwania nadajnika.",
            ParameterKeys: ["advance", "run", "baud", "txbyte", "send"]),
        new("ipc", "Łącze IPC", "Polecenia 4-bitowe, odpowiedź czytana bit po bicie z bitu 7 statusu, otwarcie kanału SER1, kolejka 20 bajtów i jej odczyt poleceniem 6.",
            ParameterKeys: []),
    ];

    protected override void OnReset()
    {
        _rig = new Rig((uint)Values["seconds"]);
        _tctrl = 0;
        _rig.P.FarReceived += b => Record("nadajnik", $"nadano {b.Value:X2}");
        _rig.LevelChanged += level => Record("PC_INTR", level == 0 ? "linia IPL: brak przerwania" : $"linia IPL: poziom {level}");
        WriteTctrl();
    }

    protected override void OnStep(long cycles) => _rig.P.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        var source = (int)Values["source"];
        var drive = (int)Values["drive"];
        switch (key)
        {
            case "run" when value != 0:
                _rig.P.Advance((long)Values["advance"] * (SinclairQlProfile.CpuClockHz / 1000));
                Record("czas", $"przesunięto o {(int)Values["advance"]} ms");
                break;
            case "signal" when value != 0:
                _rig.P.SignalInterrupt((byte)(1 << source));
                Record("PC_INTR", $"zgłoszono: {SourceNames[source]}");
                break;
            case "setmask" when value != 0:
                _rig.P.Write(Base + 0x21, (byte)((int)Values["mask"] << 5));
                Record("PC_INTR", $"maska = {(int)Values["mask"]:X}");
                break;
            case "clearsrc" when value != 0:
                _rig.P.Write(Base + 0x21, (byte)(((int)Values["mask"] << 5) | (1 << source)));
                Record("PC_INTR", $"skasowano: {SourceNames[source]}");
                break;
            case "insert" when value != 0:
                _rig.P.InsertMicrodrive(drive, QlMicrodriveImage.Parse(Pattern), Values["protect"] == 0);
                Record("Microdrive", $"MDV{drive + 1}: kaseta włożona{(Values["protect"] != 0 ? " (chroniona)" : string.Empty)}");
                break;
            case "eject" when value != 0:
                Record("Microdrive", _rig.P.EjectMicrodrive(drive) is null ? $"MDV{drive + 1}: brak kasety" : $"MDV{drive + 1}: kaseta wyjęta");
                break;
            case "select" when value != 0:
                SelectDrive(_rig.P, drive);
                Record("Microdrive", $"PC_MCTRL: wybrany napęd {(_rig.P.SelectedMicrodrive < 0 ? "żaden" : $"MDV{_rig.P.SelectedMicrodrive + 1}")}");
                break;
            case "motor" or "baud":
                WriteTctrl();
                break;
            case "send" when value != 0:
                _rig.P.Write(Base + 0x22, (byte)(int)Values["txbyte"]);
                Record("nadajnik", $"zapis {(int)Values["txbyte"]:X2}");
                break;
        }
    }

    private void WriteTctrl()
    {
        _tctrl = (byte)((int)Values["baud"] | (Values["motor"] != 0 ? 0x10 : 0));
        _rig.P.Write(Base + 0x02, _tctrl);
    }

    private static void SelectDrive(Zx8302Peripheral p, int drive)
    {
        p.Write(Base + 0x20, 0x02);
        p.Write(Base + 0x20, 0x01);
        if (drive == 1)
        {
            p.Write(Base + 0x20, 0x02);
            p.Write(Base + 0x20, 0x00);
        }
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var p = _rig.P;
        var seconds = p.RtcSeconds;
        return
        [
            new("RTC[3]", 0x00, (byte)(seconds >> 24)),
            new("RTC[2]", 0x01, (byte)(seconds >> 16)),
            new("RTC[1]", 0x02, (byte)(seconds >> 8)),
            new("RTC[0]", 0x03, (byte)seconds, $"{seconds} s"),
            new("PC_TCTRL", 0x02, _tctrl, p.IsMicrodriveMotorOn ? "Microdrive, silnik włączony" : (_tctrl & 0x10) != 0 ? "Microdrive" : $"szeregowy {p.SerialBaud} bd, kanał {p.SerialTransmitChannel + 1}"),
            new("PC_MCTRL", 0x20, p.Control),
            new("STATUS", 0x20, p.Read(Base + 0x20), "bit 2 RXRD, bit 3 szczelina, bit 7 IPC"),
            new("PC_INTR", 0x21, p.Read(Base + 0x21), $"oczekujące {p.PendingInterrupts:X2}, maska {p.InterruptMask:X2}"),
            new("MDV DANE", 0x22, p.MicrodriveData, p.SelectedMicrodrive < 0 ? "bez wyboru" : $"MDV{p.SelectedMicrodrive + 1}"),
            new("IPL", 0x00, (byte)p.InterruptLevel, p.InterruptLevel == 0 ? "brak" : "poziom 2"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "rtc" => RtcChecks(),
        "interrupts" => InterruptChecks(),
        "microdrive" => MicrodriveChecks(),
        "serial" => SerialChecks(),
        "ipc" => IpcChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> RtcChecks()
    {
        const long second = SinclairQlProfile.CpuClockHz;
        var rig = new Rig(0x01020304);
        yield return DemoCheck.Equal("Cztery bajty zegara big-endian od 0x18000", "01 02 03 04", string.Join(' ', Enumerable.Range(0, 4).Select(i => $"{rig.P.Read(Base + (uint)i):X2}")));

        rig.P.Advance(second - 1);
        yield return DemoCheck.Equal("Tuż przed upływem sekundy zegar stoi", 0x01020304u, rig.P.RtcSeconds);
        rig.P.Advance(1);
        yield return DemoCheck.Equal("Po 7 500 000 cykli zegar tyka o 1", 0x01020305u, rig.P.RtcSeconds);
        yield return DemoCheck.Equal("Najmłodszy bajt (0x18003) zmienił się na 05", (byte)0x05, rig.P.Read(Base + 3));

        rig.P.Advance(3 * second);
        yield return DemoCheck.Equal("Jeden duży krok o 3 sekundy dodaje 3", 0x01020308u, rig.P.RtcSeconds);

        var carry = new Rig(0x000000FF);
        carry.P.Advance(second);
        yield return DemoCheck.Equal("Przeniesienie 0xFF → 0x100 obejmuje bajt 0x18002", "00 00 01 00", string.Join(' ', Enumerable.Range(0, 4).Select(i => $"{carry.P.Read(Base + (uint)i):X2}")));

        var written = new Rig(5);
        written.P.Write(Base + 0x03, 0x77);
        yield return DemoCheck.Equal("Zapis do 0x18003 nie zmienia zegara (SDATE nie jest modelowany)", 5u, written.P.RtcSeconds);
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        const long frame = Zx8302Peripheral.CyclesPerFrame;
        var rig = new Rig();
        rig.P.Advance(frame - 1);
        yield return DemoCheck.True("Przed końcem ramki nie ma przerwania", rig.Level == 0 && (rig.P.PendingInterrupts & 0x08) == 0, "IPL 0, bit 3 = 0", $"IPL {rig.Level}, oczekujące {rig.P.PendingInterrupts:X2}");
        rig.P.Advance(1);
        yield return DemoCheck.True("Po 150 000 cykli bit 3 (ramka) jest ustawiony i IPL = 2", rig.Level == 2 && (rig.P.PendingInterrupts & 0x08) != 0, "IPL 2, bit 3 = 1", $"IPL {rig.Level}, oczekujące {rig.P.PendingInterrupts:X2}");
        yield return DemoCheck.Equal("Odczyt 0x18021 pokazuje oczekujące źródła (maska 0)", (byte)0x08, rig.P.Read(Base + 0x21));

        rig.P.Write(Base + 0x21, 0x08);
        yield return DemoCheck.True("Zapis jedynki w bicie 3 kasuje ramkę i zdejmuje IPL", rig.Level == 0 && rig.P.PendingInterrupts == 0, "IPL 0, brak oczekujących", $"IPL {rig.Level}, oczekujące {rig.P.PendingInterrupts:X2}");

        var masked = new Rig();
        masked.P.SignalInterrupt(0x01);
        yield return DemoCheck.True("Źródło 0 (GAP) przy masce 0 jest oczekujące, ale nie podnosi IPL", masked.P.PendingInterrupts == 0x01 && masked.Level == 0, "oczekujące 01, IPL 0", $"oczekujące {masked.P.PendingInterrupts:X2}, IPL {masked.Level}");
        masked.P.Write(Base + 0x21, 0x20);
        yield return DemoCheck.True("Bit 5 maski włącza źródło 0 (zapis maski nie kasuje oczekujących)", masked.Level == 2 && masked.P.PendingInterrupts == 0x01 && masked.P.InterruptMask == 0x20, "IPL 2, oczekujące 01, maska 20", $"IPL {masked.Level}, oczekujące {masked.P.PendingInterrupts:X2}, maska {masked.P.InterruptMask:X2}");
        masked.P.Write(Base + 0x21, 0x21);
        yield return DemoCheck.True("Zapis 0x21 (maska 20 + jedynka w bicie 0) kasuje źródło i zostawia maskę", masked.Level == 0 && masked.P.PendingInterrupts == 0 && masked.P.InterruptMask == 0x20, "IPL 0, maska 20", $"IPL {masked.Level}, maska {masked.P.InterruptMask:X2}");

        var wrong = new Rig();
        wrong.P.SignalInterrupt(0x02);
        wrong.P.Write(Base + 0x21, 0x80);
        yield return DemoCheck.True("Maska bitu 7 dotyczy źródła 2, nie 1", wrong.Level == 0, "IPL 0", $"IPL {wrong.Level}");
        wrong.P.Write(Base + 0x21, 0x40);
        yield return DemoCheck.True("Maska bitu 6 włącza źródło 1", wrong.Level == 2, "IPL 2", $"IPL {wrong.Level}");

        var always = new Rig();
        always.P.SignalInterrupt(0x10);
        yield return DemoCheck.True("Źródło 4 (zewnętrzne) jest zawsze włączone", always.Level == 2, "IPL 2", $"IPL {always.Level}");

        var high = new Rig();
        high.P.SignalInterrupt(0xE0);
        yield return DemoCheck.Equal("Bity 5–7 nie są źródłami: SignalInterrupt je odrzuca", (byte)0, high.P.PendingInterrupts);

        yield return DemoCheck.Equal("Potwierdzenie przerwania poziomu 2 zwraca 0xFF (autowektor)", (byte)0xFF, new Rig().P.AcknowledgeInterrupt(2));
    }

    private static IEnumerable<DemoCheck> MicrodriveChecks()
    {
        var rig = new Rig();
        yield return DemoCheck.True("Napędy są puste po uruchomieniu", !rig.P.IsMicrodriveReady(0) && !rig.P.IsMicrodriveReady(1), "puste", "zajęte");
        rig.P.InsertMicrodrive(0, QlMicrodriveImage.Parse(Pattern), writable: true);
        rig.P.InsertMicrodrive(1, QlMicrodriveImage.Parse(Pattern), writable: false);
        yield return DemoCheck.True("Włożona kaseta: MDV1 zapisywalna, MDV2 chroniona", rig.P.IsMicrodriveReady(0) && !rig.P.IsMicrodriveWriteProtected(0) && rig.P.IsMicrodriveWriteProtected(1), "MDV1 rw, MDV2 ro", $"MDV2 ochrona = {rig.P.IsMicrodriveWriteProtected(1)}");

        rig.P.Write(Base + 0x20, 0x02);
        rig.P.Write(Base + 0x20, 0x01);
        yield return DemoCheck.Equal("PC_MCTRL: bit 1 w górę, potem opadanie z bitem 0 = 1 wybiera MDV1", 0, rig.P.SelectedMicrodrive);
        rig.P.Write(Base + 0x20, 0x02);
        rig.P.Write(Base + 0x20, 0x00);
        yield return DemoCheck.Equal("Kolejne opadanie bitu 1 z bitem 0 = 0 przesuwa wybór na MDV2", 1, rig.P.SelectedMicrodrive);
        rig.P.Write(Base + 0x20, 0x02);
        rig.P.Write(Base + 0x20, 0x00);
        yield return DemoCheck.Equal("Po ostatnim napędzie wybór wygasa (model ma dwa napędy)", -1, rig.P.SelectedMicrodrive);

        var run = new Rig();
        run.P.InsertMicrodrive(0, QlMicrodriveImage.Parse(Pattern), writable: true);
        run.P.Write(Base + 0x20, 0x02);
        run.P.Write(Base + 0x20, 0x01);
        yield return DemoCheck.True("Bez trybu Microdrive w PC_TCTRL silnik stoi", !run.P.IsMicrodriveMotorOn, "silnik wyłączony", "włączony");
        run.P.Write(Base + 0x02, 0x10);
        yield return DemoCheck.True("PC_TCTRL = 0x10 przy wybranym napędzie z kasetą włącza silnik", run.P.IsMicrodriveMotorOn, "silnik włączony", "wyłączony");

        run.P.Advance(299);
        yield return DemoCheck.Equal("Przed upływem 300 cykli bajt nie jest gotowy (RXRD = 0)", 0, run.P.Read(Base + 0x20) & 0x04);
        run.P.Advance(1);
        yield return DemoCheck.Equal("Po 300 cyklach (40 µs) RXRD = 1", 0x04, run.P.Read(Base + 0x20) & 0x04);
        yield return DemoCheck.Equal("Odczyt 0x18022 zwraca bajt ze ścieżki 0 (pozycja 0)", Pattern[0], run.P.Read(Base + 0x22));
        yield return DemoCheck.Equal("Odczyt danych kasuje RXRD", 0, run.P.Read(Base + 0x20) & 0x04);
        run.P.Advance(300);
        yield return DemoCheck.Equal("Następny bajt (pozycja 1) czyta się z 0x18023", Pattern[1], run.P.Read(Base + 0x23));

        var gap = new Rig();
        gap.P.InsertMicrodrive(0, QlMicrodriveImage.Parse(Pattern), writable: true);
        gap.P.Write(Base + 0x20, 0x02);
        gap.P.Write(Base + 0x20, 0x01);
        gap.P.Write(Base + 0x02, 0x10);
        gap.P.Advance(300L * QlMicrodriveImage.SectorGapOffset);
        yield return DemoCheck.Equal("Przed szczeliną sektora (offset 0x236) flaga GAP = 0", 0, gap.P.Read(Base + 0x20) & 0x08);
        gap.P.Advance(300);
        yield return DemoCheck.True("Bajt o offsecie 0x236 ustawia flagę GAP i zgłasza źródło 0", (gap.P.Read(Base + 0x20) & 0x08) != 0 && (gap.P.PendingInterrupts & 0x01) != 0, "GAP = 1, źródło 0", $"status {gap.P.Read(Base + 0x20):X2}, oczekujące {gap.P.PendingInterrupts:X2}");
        gap.P.Advance(300L * (QlMicrodriveImage.SectorLength - QlMicrodriveImage.SectorGapOffset));
        yield return DemoCheck.Equal("Początek następnego sektora kasuje flagę GAP", 0, gap.P.Read(Base + 0x20) & 0x08);

        var write = new Rig();
        write.P.InsertMicrodrive(0, QlMicrodriveImage.Parse(Pattern), writable: true);
        write.P.Write(Base + 0x23, 0xAB);
        write.P.Write(Base + 0x20, 0x02);
        write.P.Write(Base + 0x20, 0x01);
        write.P.Write(Base + 0x02, 0x10);
        write.P.Write(Base + 0x20, 0x0C);
        write.P.Advance(300);
        yield return DemoCheck.True("Tryb zapisu (PC_MCTRL 0x0C) wpisuje bajt do strumienia i oznacza kasetę jako zmienioną", write.P.GetMicrodriveImage(0)!.ReadByte(0) == 0xAB && write.P.ConsumeDriveDirty(0), "bajt 0 = AB, dirty", $"bajt 0 = {write.P.GetMicrodriveImage(0)!.ReadByte(0):X2}");

        var protectedRig = new Rig();
        protectedRig.P.InsertMicrodrive(0, QlMicrodriveImage.Parse(Pattern), writable: false);
        protectedRig.P.Write(Base + 0x23, 0xAB);
        protectedRig.P.Write(Base + 0x20, 0x02);
        protectedRig.P.Write(Base + 0x20, 0x01);
        protectedRig.P.Write(Base + 0x02, 0x10);
        protectedRig.P.Write(Base + 0x20, 0x0C);
        protectedRig.P.Advance(300);
        yield return DemoCheck.True("Kaseta chroniona ignoruje zapis", protectedRig.P.GetMicrodriveImage(0)!.ReadByte(0) == Pattern[0] && !protectedRig.P.ConsumeDriveDirty(0), "bajt 0 bez zmian", $"bajt 0 = {protectedRig.P.GetMicrodriveImage(0)!.ReadByte(0):X2}");

        var empty = new Rig();
        empty.P.Write(Base + 0x20, 0x02);
        empty.P.Write(Base + 0x20, 0x01);
        empty.P.Write(Base + 0x02, 0x10);
        empty.P.Advance(300);
        yield return DemoCheck.True("Wybrany napęd bez kasety stale pokazuje GAP (brak taśmy)", (empty.P.Read(Base + 0x20) & 0x08) != 0, "GAP = 1", $"status {empty.P.Read(Base + 0x20):X2}");

        rig.P.Write(Base + 0x20, 0x02);
        rig.P.Write(Base + 0x20, 0x01);
        rig.P.EjectMicrodrive(0);
        yield return DemoCheck.True("Wyjęcie kasety z wybranego napędu zdejmuje wybór", !rig.P.IsMicrodriveReady(0) && rig.P.SelectedMicrodrive == -1, "pusty, wybór -1", $"wybór {rig.P.SelectedMicrodrive}");
    }

    private static IEnumerable<DemoCheck> SerialChecks()
    {
        int[] bauds = [75, 300, 600, 1200, 2400, 4800, 9600, 19200];
        var rig = new Rig();
        var all = true;
        for (var i = 0; i < 8; i++)
        {
            rig.P.Write(Base + 0x02, (byte)i);
            all &= rig.P.SerialBaud == bauds[i];
        }
        yield return DemoCheck.True("Bity 0–2 PC_TCTRL wybierają szybkość 75…19200", all, "8 wartości zgodnych", "rozbieżność");
        rig.P.Write(Base + 0x02, 0x08);
        yield return DemoCheck.Equal("Bit 3 PC_TCTRL wybiera kanał SER2", 1, rig.P.SerialTransmitChannel);

        var tx = new Rig();
        tx.P.Write(Base + 0x02, 6);
        tx.P.Write(Base + 0x22, 0x41);
        const long frame = (11L * SinclairQlProfile.CpuClockHz + 9600 - 1) / 9600;
        tx.P.Advance(frame - 1);
        yield return DemoCheck.True("Ramka 11 bitów przy 9600 bd trwa 8594 cykle: wcześniej nic nie wychodzi", tx.Far.Count == 0, "0 bajtów", $"{tx.Far.Count} bajtów");
        tx.P.Advance(1);
        yield return DemoCheck.True("Po pełnej ramce bajt wychodzi i zgłasza źródło 2 (nadajnik)", tx.Far.SequenceEqual(new byte[] { 0x41 }) && (tx.P.PendingInterrupts & 0x04) != 0, "41, źródło 2", $"{tx.Far.Count} bajtów, oczekujące {tx.P.PendingInterrupts:X2}");

        var queue = new Rig();
        queue.P.Write(Base + 0x02, 7);
        for (var i = 0; i < 25; i++) queue.P.Write(Base + 0x22, (byte)i);
        queue.P.Advance(30L * ((11L * SinclairQlProfile.CpuClockHz + 19200 - 1) / 19200));
        yield return DemoCheck.Equal("Kolejka nadawcza mieści 20 bajtów, nadmiar ginie", 20, queue.Far.Count);
        yield return DemoCheck.True("Kolejność FIFO: 0, 1, …, 19", queue.Far.SequenceEqual(Enumerable.Range(0, 20).Select(static i => (byte)i)), "0..19", string.Join(' ', queue.Far.Take(6).Select(static b => $"{b:X2}")) + " …");

        var mdv = new Rig();
        mdv.P.Write(Base + 0x02, 0x10);
        mdv.P.Write(Base + 0x22, 0x55);
        mdv.P.Advance(100_000);
        yield return DemoCheck.True("W trybie Microdrive zapis 0x18022 nie trafia do nadajnika szeregowego", mdv.Far.Count == 0, "0 bajtów", $"{mdv.Far.Count}");
    }

    private static IEnumerable<DemoCheck> IpcChecks()
    {
        var rig = new Rig();
        Command(rig, 1);
        yield return DemoCheck.Equal("Polecenie 1 (status) bez klawiszy i danych: odpowiedź 00", 0, ReadBits(rig, 8));

        Command(rig, 2);
        yield return DemoCheck.True("Polecenie 2 otwiera kanał SER1 i wybiera go jako cel nadawania", rig.P.Ipc.IsSerialChannelOpen(0) && rig.P.Ipc.SelectedSerialChannel == 0, "SER1 otwarty, wybrany", $"otwarty {rig.P.Ipc.IsSerialChannelOpen(0)}, wybór {rig.P.Ipc.SelectedSerialChannel}");

        var sent = rig.P.TrySendToComputer(0x11) && rig.P.TrySendToComputer(0x22) && rig.P.TrySendToComputer(0x33);
        yield return DemoCheck.True("Bajty z linii szeregowej trafiają do kolejki IPC", sent && rig.P.Ipc.PendingSerialBytes(0) == 3, "3 w kolejce", $"{rig.P.Ipc.PendingSerialBytes(0)}");
        Command(rig, 1);
        yield return DemoCheck.Equal("Status: bit 4 oznacza dane na SER1", 0x10, ReadBits(rig, 8));

        Command(rig, 6);
        var count = ReadBits(rig, 8);
        var data = new[] { ReadBits(rig, 8), ReadBits(rig, 8), ReadBits(rig, 8) };
        yield return DemoCheck.True("Polecenie 6 oddaje liczbę bajtów (3) i potem same bajty w kolejności FIFO", count == 3 && data.SequenceEqual(new[] { 0x11, 0x22, 0x33 }), "3: 11 22 33", $"{count}: {string.Join(' ', data.Select(static d => $"{d:X2}"))}");
        yield return DemoCheck.Equal("Po odczycie kolejka jest pusta", 0, rig.P.Ipc.PendingSerialBytes(0));

        var filled = 0;
        while (rig.P.TrySendToComputer((byte)filled)) filled++;
        yield return DemoCheck.Equal("Kolejka kanału mieści 20 bajtów (QlIpcHle.SerialQueueCapacity)", QlIpcHle.SerialQueueCapacity, filled);

        Command(rig, 4);
        yield return DemoCheck.True("Polecenie 4 zamyka SER1, czyści kolejkę i odcina nadawanie", !rig.P.Ipc.IsSerialChannelOpen(0) && rig.P.Ipc.PendingSerialBytes(0) == 0 && !rig.P.TrySendToComputer(0x01), "zamknięty, pusty, odmowa", $"otwarty {rig.P.Ipc.IsSerialChannelOpen(0)}");

        Command(rig, 1);
        ReadBits(rig, 3);
        rig.P.Write(Base + 0x03, 0x01);
        yield return DemoCheck.Equal("Zapis 1 do 0x18003 (init łącza) porzuca niedoczytaną odpowiedź", 0, rig.P.Read(Base + 0x20) & 0x80);
    }

    private static void Command(Rig rig, int command)
    {
        for (var bit = 3; bit >= 0; bit--) rig.P.Write(Base + 0x03, (byte)(0x0C | (((command >> bit) & 1) << 1)));
    }

    private static int ReadBits(Rig rig, int count)
    {
        var value = 0;
        for (var i = 0; i < count; i++)
        {
            rig.P.Write(Base + 0x03, 0x0C);
            value = (value << 1) | ((rig.P.Read(Base + 0x20) >> 7) & 1);
        }
        return value;
    }

    private static byte[] BuildPattern()
    {
        var bytes = new byte[QlMicrodriveImage.StreamLength];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)((i * 7 + 1) & 0xFF);
        return bytes;
    }

    private sealed class Rig
    {
        public Zx8302Peripheral P { get; }
        public int Level { get; private set; }
        public List<byte> Far { get; } = [];
        public event Action<int>? LevelChanged;

        public Rig(uint seconds = 0)
        {
            P = new Zx8302Peripheral(new Zx8301Video(), OnLevel, seconds);
            P.FarReceived += b => Far.Add(b.Value);
        }

        private void OnLevel(int level)
        {
            if (level == Level) return;
            Level = level;
            LevelChanged?.Invoke(level);
        }
    }
}
