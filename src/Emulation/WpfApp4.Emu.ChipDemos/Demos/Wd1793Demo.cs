using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// WD1793 na dyskietce w pamięci (40 ścieżek, 2 strony, 10 sektorów po 256 B): komendy Type I (Restore, Seek, Step), Type II (Read/Write Sector,
/// także wielosektorowe), Read Address oraz Type IV (Force Interrupt). Host (skrypt) obsługuje DRQ bajt po bajcie jak sterownik Kaypro/TRS-80;
/// status czytamy dopiero po komendzie, bo odczyt STATUS kasuje INTRQ.
/// </summary>
public sealed class Wd1793Demo : ChipDemo
{
    private const long ClockHzValue = 2_500_000;
    private const byte StBusy = 0x01, StDrq = 0x02, StIndex = 0x02, StLost = 0x04, StTrack0 = 0x04, StCrc = 0x08, StRnf = 0x10, StWriteProtect = 0x40, StNotReady = 0x80;

    private Rig _rig = new(writable: true);
    private byte _lastStatus;
    private bool _lastIrq;
    private string _lastText = "";

    public override string Id => "wd1793";
    public override string Chip => "WD1793";
    public override string Group => "Wieloplatformowe";
    public override string Title => "WD1793 — komendy Type I/II/IV";
    public override string Description => "Kontroler dyskietek WD1793/WD177x: Restore, Seek, Step, Read/Write Sector, Read Address i Force Interrupt na dyskietce w pamięci. Skrypt obsługuje DRQ jak sterownik i sprawdza bity STATUS (BUSY, DRQ, TR00, RNF, LOST DATA, WRITE PROTECT) oraz INTRQ.";
    public override long ClockHz => ClockHzValue;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("track", "Ścieżka (Seek, Read/Write)", DemoParameterKind.Number, 5, 0, 39),
        new("sector", "Sektor", DemoParameterKind.Number, 3, 1, 10),
        new("side", "Strona", DemoParameterKind.Number, 0, 0, 1),
        new("restore", "Restore (do ścieżki 0)", DemoParameterKind.Action, 0),
        new("seek", "Seek na ścieżkę", DemoParameterKind.Action, 0),
        new("read", "Read Sector", DemoParameterKind.Action, 0),
        new("write", "Write Sector", DemoParameterKind.Action, 0),
        new("force", "Force Interrupt (natychmiastowy)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("seek-restore", "Restore, Seek i Step", "Restore kończy się bitem TR00, Seek ustawia rejestr TRACK, Step bez aktualizacji nie rusza TRACK, a Seek z weryfikacją poza dyskiem daje błąd.",
            ParameterKeys: ["track", "restore", "seek"]),
        new("read-sector", "Read Sector i Read Address", "Komenda 80h: BUSY+DRQ, 256 B odbieranych bajt po bajcie, INTRQ na końcu; nieistniejący sektor to RNF, zignorowany DRQ to LOST DATA; Read Address zwraca ID z CRC.",
            ParameterKeys: ["track", "sector", "side", "read"]),
        new("write-sector", "Write Sector", "Komenda A0h przyjmuje 256 B przy DRQ i zapisuje sektor; zabezpieczona dyskietka daje WRITE PROTECT, nieistniejący sektor RNF.",
            ParameterKeys: ["track", "sector", "side", "write"]),
        new("force-interrupt", "Force Interrupt", "D0h przerywa trwającą komendę bez INTRQ, D8h zgłasza INTRQ natychmiast, D4h czeka na impuls indeksu, D2h na utratę gotowości napędu.",
            ParameterKeys: ["force"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig(writable: true);
        _lastStatus = 0;
        _lastIrq = false;
        _lastText = "";
    }

    protected override void OnStep(long cycles) => _rig.Fdc.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (value == 0) return;
        var track = (byte)(int)Values["track"];
        var sector = (byte)(int)Values["sector"];
        var side = (int)Values["side"];
        switch (key)
        {
            case "restore":
                Finish("Restore", _rig.Command(0x00), $"TRACK={_rig.Fdc.CaptureState().Track}");
                break;
            case "seek":
                Finish("Seek", _rig.Seek(track), $"TRACK={_rig.Fdc.CaptureState().Track}");
                break;
            case "read":
            {
                var result = _rig.ReadSector(track, sector, side);
                Finish("Read Sector", result.Result, $"{result.Data.Length} B, pierwszy bajt {(result.Data.Length > 0 ? result.Data[0] : 0):X2}");
                break;
            }
            case "write":
            {
                var data = Enumerable.Range(0, Rig.SectorSize).Select(static i => (byte)(0xA5 ^ i)).ToArray();
                Finish("Write Sector", _rig.WriteSector(track, sector, side, data), $"{data.Length} B zapisano");
                break;
            }
            case "force":
                _rig.Fdc.Out(0, 0xD8);
                _lastIrq = _rig.Fdc.InterruptRequest;
                Record("FDC", $"Force Interrupt D8: INTRQ={(_lastIrq ? 1 : 0)}");
                _lastText = "Force Interrupt natychmiastowy";
                break;
        }
    }

    private void Finish(string name, CommandResult result, string detail)
    {
        _lastStatus = result.Status;
        _lastIrq = result.Irq;
        _lastText = $"{name}: STATUS={result.Status:X2} [{Flags(result.Status)}] INTRQ={(result.Irq ? 1 : 0)}; {detail}";
        Record("FDC", _lastText);
        if (result.Irq) Record("FDC", "INTRQ");
    }

    private static string Flags(byte status)
    {
        var names = new List<string>();
        if ((status & StBusy) != 0) names.Add("BUSY");
        if ((status & StNotReady) != 0) names.Add("NOT READY");
        if ((status & StWriteProtect) != 0) names.Add("WP");
        if ((status & StRnf) != 0) names.Add("RNF/SEEK");
        if ((status & StCrc) != 0) names.Add("CRC");
        if ((status & StLost) != 0) names.Add("LOST/TR00");
        return names.Count == 0 ? "ok" : string.Join(' ', names);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "seek-restore" => SeekChecks(cancellationToken),
        "read-sector" => ReadChecks(cancellationToken),
        "write-sector" => WriteChecks(cancellationToken),
        "force-interrupt" => ForceChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> SeekChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig(writable: true);
        var seek = rig.Seek(17);
        var state = rig.Fdc.CaptureState();
        yield return DemoCheck.True("Seek 17: rejestr TRACK = 17, TR00 wyczyszczony, INTRQ", state.Track == 17 && (seek.Status & StTrack0) == 0 && seek.Irq && (seek.Status & StBusy) == 0, "TRACK 17, TR00=0, INTRQ", $"TRACK {state.Track}, STATUS {seek.Status:X2}, INTRQ {seek.Irq}");

        cancellationToken.ThrowIfCancellationRequested();
        var restore = rig.Command(0x00);
        yield return DemoCheck.True("Restore: TR00 (bit 2) ustawiony, TRACK = 0, INTRQ", (restore.Status & StTrack0) != 0 && rig.Fdc.CaptureState().Track == 0 && restore.Irq, "TR00=1, TRACK 0, INTRQ", $"STATUS {restore.Status:X2}, TRACK {rig.Fdc.CaptureState().Track}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Command(0x50); // Step In z aktualizacją (u=1)
        yield return DemoCheck.Equal("Step In z aktualizacją (u=1): TRACK 0 → 1", (byte)1, rig.Fdc.CaptureState().Track);
        rig.Command(0x70); // Step Out z aktualizacją
        yield return DemoCheck.Equal("Step Out z aktualizacją: TRACK 1 → 0", (byte)0, rig.Fdc.CaptureState().Track);

        cancellationToken.ThrowIfCancellationRequested();
        var stepIn = rig.Command(0x40); // Step In bez aktualizacji TRACK (u=0)
        var afterStepNoUpdate = rig.Fdc.CaptureState().Track;
        yield return DemoCheck.True("Step In bez aktualizacji (u=0): głowica rusza (TR00 gaśnie), TRACK zostaje 0", (stepIn.Status & StTrack0) == 0 && afterStepNoUpdate == 0, "TR00=0, TRACK 0", $"STATUS {stepIn.Status:X2}, TRACK {afterStepNoUpdate}");

        cancellationToken.ThrowIfCancellationRequested();
        var verifyRig = new Rig(writable: true);
        verifyRig.Fdc.Out(3, 200);
        var verify = verifyRig.Command(0x14); // Seek z weryfikacją (V=1) na ścieżkę, której dysk nie ma
        yield return DemoCheck.True("Seek z weryfikacją poza dyskiem (ścieżka 200): bit 4 (SEEK ERROR)", (verify.Status & StRnf) != 0, "bit 4 = 1", $"{verify.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var protectedRig = new Rig(writable: false);
        var wp = protectedRig.Command(0x00);
        yield return DemoCheck.True("Dyskietka zabezpieczona: Type I pokazuje WRITE PROTECT (bit 6)", (wp.Status & StWriteProtect) != 0, "bit 6 = 1", $"{wp.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var indexRig = new Rig(writable: true);
        var atIndex = (indexRig.Fdc.In(0) & StIndex) != 0;
        indexRig.Fdc.Advance(100_000);
        var offIndex = (indexRig.Fdc.In(0) & StIndex) == 0;
        indexRig.Fdc.Advance(400_000);
        var backAtIndex = (indexRig.Fdc.In(0) & StIndex) != 0;
        yield return DemoCheck.True("Impuls INDEX (bit 1 Type I) wraca co obrót (500 000 cykli)", atIndex && offIndex && backAtIndex, "1, 0, 1", $"{(atIndex ? 1 : 0)}, {(offIndex ? 0 : 1)}, {(backAtIndex ? 1 : 0)}");

        cancellationToken.ThrowIfCancellationRequested();
        var ejectRig = new Rig(writable: true);
        ejectRig.Fdc.Eject(0);
        yield return DemoCheck.True("Brak dyskietki: NOT READY (bit 7)", (ejectRig.Fdc.In(0) & StNotReady) != 0, "bit 7 = 1", "STATUS bez dyskietki");
    }

    private static IEnumerable<DemoCheck> ReadChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig(writable: true);
        var read = rig.ReadSector(3, 5, 1);
        var expected = Rig.Pattern(3, 1, 5);
        yield return DemoCheck.True("Read Sector 3/1/5: 256 B == wzorzec dyskietki", read.Data.SequenceEqual(expected), "256 B wzorca", $"{read.Data.Length} B");
        yield return DemoCheck.True("Koniec komendy: BUSY i DRQ zgaszone, INTRQ, brak błędów", (read.Result.Status & (StBusy | StDrq | StRnf | StCrc | StLost)) == 0 && read.Result.Irq, "STATUS bez błędów, INTRQ", $"STATUS {read.Result.Status:X2}, INTRQ {read.Result.Irq}");

        cancellationToken.ThrowIfCancellationRequested();
        var mid = new Rig(writable: true);
        mid.Seek(3);
        mid.Fdc.SelectedSide = 0;
        mid.Fdc.Out(2, 5);
        mid.Fdc.Out(0, 0x80);
        mid.Fdc.Advance(110);
        var status = mid.Fdc.In(0);
        yield return DemoCheck.True("W trakcie odczytu: BUSY + DRQ (STATUS = 03)", (status & (StBusy | StDrq)) == (StBusy | StDrq), "03", $"{status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var side0 = rig.ReadSector(3, 5, 0).Data;
        yield return DemoCheck.True("Strona 0 i strona 1 tego samego sektora to różne dane", !side0.SequenceEqual(read.Data) && side0.SequenceEqual(Rig.Pattern(3, 0, 5)), "inne bajty, wzorzec strony 0", side0.SequenceEqual(read.Data) ? "takie same" : "różne");

        cancellationToken.ThrowIfCancellationRequested();
        var missing = rig.ReadSector(3, 42, 0);
        yield return DemoCheck.True("Sektor 42 nie istnieje: RNF (bit 4), INTRQ, brak danych", (missing.Result.Status & StRnf) != 0 && missing.Result.Irq && missing.Data.Length == 0, "RNF, INTRQ, 0 B", $"STATUS {missing.Result.Status:X2}, {missing.Data.Length} B");

        cancellationToken.ThrowIfCancellationRequested();
        var lost = rig.ReadSector(3, 5, 0, service: false);
        yield return DemoCheck.True("DRQ bez obsługi: LOST DATA (bit 2)", (lost.Result.Status & StLost) != 0, "bit 2 = 1", $"{lost.Result.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var multi = rig.ReadSector(3, 8, 0, command: 0x90);
        yield return DemoCheck.True("Read Sector wielosektorowy (90h) od sektora 8: 3 × 256 B (sektory 8, 9, 10)", multi.Data.Length == 3 * Rig.SectorSize && multi.Data.AsSpan(0, Rig.SectorSize).SequenceEqual(Rig.Pattern(3, 0, 8)) && multi.Data.AsSpan(2 * Rig.SectorSize).SequenceEqual(Rig.Pattern(3, 0, 10)), "768 B, sektory 8..10", $"{multi.Data.Length} B");

        cancellationToken.ThrowIfCancellationRequested();
        var address = rig.ReadAddress(7);
        var crcOk = address.Length == 6 && Crc16([0xFE, address[0], address[1], address[2], address[3]]) == (ushort)(address[4] << 8 | address[5]);
        yield return DemoCheck.True("Read Address: ID = ścieżka 7, strona 0, kod rozmiaru 1 (256 B), CRC-CCITT zgodne",
            address.Length == 6 && address[0] == 7 && address[1] == 0 && address[3] == 1 && crcOk, "07 00 sektor 01 + CRC", Convert.ToHexString(address));
    }

    private static IEnumerable<DemoCheck> WriteChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig(writable: true);
        var data = Enumerable.Range(0, Rig.SectorSize).Select(static i => (byte)(0xC3 ^ (i * 5))).ToArray();
        var neighbourBefore = rig.Disk.ReadSector(2, 0, 8).ToArray();
        var write = rig.WriteSector(2, 7, 0, data);
        yield return DemoCheck.True("Write Sector 2/0/7: bez błędów, INTRQ, BUSY/DRQ zgaszone", (write.Status & (StBusy | StDrq | StRnf | StCrc | StLost | StWriteProtect)) == 0 && write.Irq, "STATUS bez błędów, INTRQ", $"STATUS {write.Status:X2}, INTRQ {write.Irq}");
        yield return DemoCheck.True("Sektor na dyskietce == 256 B wysłanych przy DRQ", rig.Disk.ReadSector(2, 0, 7).ToArray().SequenceEqual(data), "256 B z hosta", "porównanie z dyskietką");

        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.True("Odczyt zapisanego sektora zwraca te same bajty", rig.ReadSector(2, 7, 0).Data.SequenceEqual(data), "256 B", "odczyt Read Sector");
        yield return DemoCheck.True("Sąsiedni sektor (8) nietknięty", rig.Disk.ReadSector(2, 0, 8).ToArray().SequenceEqual(neighbourBefore), "bez zmian", "porównanie");

        cancellationToken.ThrowIfCancellationRequested();
        var protectedRig = new Rig(writable: false);
        var before = protectedRig.Disk.ReadSector(2, 0, 7).ToArray();
        var blocked = protectedRig.WriteSector(2, 7, 0, data);
        yield return DemoCheck.True("Dyskietka zabezpieczona: WRITE PROTECT (bit 6), dane bez zmian", (blocked.Status & StWriteProtect) != 0 && protectedRig.Disk.ReadSector(2, 0, 7).ToArray().SequenceEqual(before), "bit 6 = 1, brak zapisu", $"{blocked.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var missing = rig.WriteSector(2, 42, 0, data);
        yield return DemoCheck.True("Sektor 42 nie istnieje: RNF (bit 4)", (missing.Status & StRnf) != 0, "bit 4 = 1", $"{missing.Status:X2}");
    }

    private static IEnumerable<DemoCheck> ForceChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig(writable: true);
        rig.Fdc.Out(3, 39);
        rig.Fdc.Out(0, 0x10);
        rig.Fdc.Advance(1_000);
        var busyBefore = (rig.Fdc.CaptureState().Status & StBusy) != 0;
        rig.Fdc.Out(0, 0xD0);
        var stateAfter = rig.Fdc.CaptureState();
        yield return DemoCheck.True("D0h w trakcie Seek: komenda przerwana (BUSY = 0) bez INTRQ", busyBefore && (stateAfter.Status & StBusy) == 0 && !rig.Fdc.InterruptRequest, "BUSY 1→0, INTRQ 0", $"BUSY {(busyBefore ? 1 : 0)}→{stateAfter.Status & StBusy}, INTRQ {rig.Fdc.InterruptRequest}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Fdc.Out(0, 0xD8);
        var immediate = rig.Fdc.InterruptRequest;
        rig.Fdc.In(0);
        yield return DemoCheck.True("D8h: INTRQ natychmiast, odczyt STATUS go kasuje", immediate && !rig.Fdc.InterruptRequest, "INTRQ 1→0", $"{immediate}→{rig.Fdc.InterruptRequest}");

        cancellationToken.ThrowIfCancellationRequested();
        var indexRig = new Rig(writable: true);
        indexRig.Fdc.Advance(100_000);
        indexRig.Fdc.Out(0, 0xD4);
        var before = indexRig.Fdc.InterruptRequest;
        indexRig.Fdc.Advance(450_000);
        yield return DemoCheck.True("D4h: INTRQ dopiero po impulsie indeksu (przed 0, po obrocie 1)", !before && indexRig.Fdc.InterruptRequest, "0 → 1", $"{before} → {indexRig.Fdc.InterruptRequest}");

        cancellationToken.ThrowIfCancellationRequested();
        var notReady = new Rig(writable: true);
        notReady.Fdc.Out(0, 0xD2);
        var armed = notReady.Fdc.InterruptRequest;
        notReady.Fdc.Eject(0);
        yield return DemoCheck.True("D2h: INTRQ przy przejściu gotowy → niegotowy (wyjęcie dyskietki)", !armed && notReady.Fdc.InterruptRequest, "0 → 1", $"{armed} → {notReady.Fdc.InterruptRequest}");

        cancellationToken.ThrowIfCancellationRequested();
        var transfer = new Rig(writable: true);
        transfer.Seek(3);
        transfer.Fdc.Out(2, 1);
        transfer.Fdc.Out(0, 0x80);
        transfer.Fdc.Advance(110);
        var drqBefore = transfer.Fdc.Drq;
        transfer.Fdc.Out(0, 0xD0);
        yield return DemoCheck.True("D0h w trakcie odczytu sektora: DRQ i BUSY zgaszone", drqBefore && !transfer.Fdc.Drq, "DRQ 1→0", $"{drqBefore}→{transfer.Fdc.Drq}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var state = _rig.Fdc.CaptureState();
        return
        [
            new("STATUS", 0, _lastStatus, $"{_lastStatus:X2} {Flags(_lastStatus)}"),
            new("TRACK", 1, state.Track),
            new("SECTOR", 2, state.Sector),
            new("DATA", 3, state.Data),
            new("INTRQ", 4, (byte)(_lastIrq ? 1 : 0), "po ostatniej komendzie (odczyt STATUS kasuje linię)"),
            new("DRQ", 5, (byte)(_rig.Fdc.Drq ? 1 : 0)),
        ];
    }

    protected override string? ReadText() => _lastText.Length == 0 ? null : _lastText;

    private static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++) crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }

        return crc;
    }

    private readonly record struct CommandResult(byte Status, bool Irq);

    private readonly record struct ReadResult(CommandResult Result, byte[] Data);

    /// <summary>Dyskietka 40×2×10×256 B; bajt = (ścieżka·7 + strona·13 + sektor·3 + offset) mod 256. Zła ścieżka/strona/sektor to ArgumentOutOfRangeException jak w prawdziwym obrazie.</summary>
    private sealed class MemDisk(bool writable) : IDiskImage
    {
        private readonly byte[] _contents = Enumerable.Range(0, 40 * 2 * 10 * Rig.SectorSize).Select(static i => Rig.PatternByte(i / (10 * Rig.SectorSize) / 2, i / (10 * Rig.SectorSize) % 2, i / Rig.SectorSize % 10 + 1, i % Rig.SectorSize)).ToArray();

        public int Tracks => 40;
        public int Sides => 2;
        public int SectorsPerTrack => 10;
        public int SectorSize => Rig.SectorSize;
        public bool IsWritable => writable;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _contents.AsMemory(Offset(track, side, sector), SectorSize);
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(_contents.AsSpan(Offset(track, side, sector), SectorSize));

        private static int Offset(int track, int side, int sector)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(track);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(track, 40);
            ArgumentOutOfRangeException.ThrowIfNegative(side);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(side, 2);
            ArgumentOutOfRangeException.ThrowIfLessThan(sector, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(sector, 10);
            return ((track * 2 + side) * 10 + sector - 1) * Rig.SectorSize;
        }
    }

    /// <summary>Kontroler z napędem 0 i hostem skryptującym DRQ. Czas biegnie po jednym cyklu na iterację transferu (byteCycles = 32).</summary>
    private sealed class Rig
    {
        public const int SectorSize = 256;

        public Rig(bool writable)
        {
            Disk = new MemDisk(writable);
            Fdc = new Wd1793(cpuClockHz: ClockHzValue);
            Fdc.Insert(0, Disk);
        }

        public Wd1793 Fdc { get; }
        public MemDisk Disk { get; }

        // BUSY ⇔ komenda ma zaplanowane zdarzenie; ReadStatus kasuje INTRQ, więc nie służy do odpytywania.
        private bool Busy => Fdc.CyclesUntilEvent != long.MaxValue;

        public static byte PatternByte(int track, int side, int sector, int offset) => (byte)(track * 7 + side * 13 + sector * 3 + offset);

        public static byte[] Pattern(int track, int side, int sector) => Enumerable.Range(0, SectorSize).Select(i => PatternByte(track, side, sector, i)).ToArray();

        public CommandResult Command(byte command)
        {
            Fdc.Out(0, command);
            for (var guard = 0; Busy && guard < 1_000; guard++) Fdc.Advance(Math.Clamp(Fdc.CyclesUntilEvent, 1, 50_000));
            return Finish();
        }

        public CommandResult Seek(byte track)
        {
            Fdc.Out(3, track);
            return Command(0x10);
        }

        public ReadResult ReadSector(byte track, byte sector, int side, bool service = true, byte command = 0x80)
        {
            Seek(track);
            Fdc.SelectedSide = side;
            Fdc.Out(2, sector);
            Fdc.Out(0, command);
            var data = new List<byte>();
            for (var guard = 0; Busy && guard < 1_000_000; guard++)
            {
                if (service && Fdc.Drq) data.Add(Fdc.In(3));
                Fdc.Advance(1);
            }

            return new(Finish(), data.ToArray());
        }

        public CommandResult WriteSector(byte track, byte sector, int side, byte[] data)
        {
            Seek(track);
            Fdc.SelectedSide = side;
            Fdc.Out(2, sector);
            Fdc.Out(0, 0xA0);
            var index = 0;
            for (var guard = 0; Busy && guard < 1_000_000; guard++)
            {
                if (Fdc.Drq) Fdc.Out(3, index < data.Length ? data[index++] : (byte)0);
                Fdc.Advance(1);
            }

            return Finish();
        }

        public byte[] ReadAddress(byte track)
        {
            Seek(track);
            Fdc.SelectedSide = 0;
            Fdc.Out(0, 0xC0);
            var data = new List<byte>();
            for (var guard = 0; Busy && guard < 100_000; guard++)
            {
                if (Fdc.Drq) data.Add(Fdc.In(3));
                Fdc.Advance(1);
            }

            Finish();
            return data.ToArray();
        }

        private CommandResult Finish()
        {
            var irq = Fdc.InterruptRequest;
            return new(Fdc.In(0), irq);
        }
    }
}
