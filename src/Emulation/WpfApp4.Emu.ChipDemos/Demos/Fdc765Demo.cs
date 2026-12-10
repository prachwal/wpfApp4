using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Komendy µPD765 (IBM PC) z prawdziwym DMA 8237 (kanał 2, 64 KiB RAM) i PIC 8259 (IRQ6 → wektor 0Eh):
/// fazy MSR, Specify, Sense, Seek/Recalibrate, Read ID, Read/Write Data przez DMA zakończone TC oraz błędy napędu i sektora.
/// Komendy i programowanie DMA wysyła host w kolejności BIOS-u INT 13h; dyskietka jest symulowanym medium w pamięci.
/// </summary>
public sealed class Fdc765Demo : ChipDemo
{
    private const long CpuClockHz = 4_772_727;
    private const int SectorSize = 512;
    private const ushort ReadBuffer = 0x1000, WriteBuffer = 0x2000;
    /// <summary>Tryby 8237 jak w BIOS-ie: single, kanał 2; 46h = zapis do pamięci (odczyt dyskietki), 4Ah = odczyt z pamięci (zapis dyskietki).</summary>
    private const byte DmaModeRead = 0x46, DmaModeWrite = 0x4A;
    private const byte TrackSectors = 9;
    private const ushort FormatTableLength = TrackSectors * 4;
    private static readonly DiskGeometry Geometry = new(40, 2, 9, SectorSize);

    private FdcRig _rig = FdcRig.Ready(null);
    private byte[] _last = [];

    public override string Id => "fdc765.commands";
    public override string Chip => "NEC µPD765 + DMA 8237 + PIC 8259";
    public override string Group => "Wieloplatformowe";
    public override string Title => "NEC 765 — komendy, fazy i DMA";
    public override string Description => "Wykonuje komendy kontrolera dyskietek: Seek, Recalibrate, Read ID, Read/Write Data przez prawdziwy kanał 2 DMA 8237 do RAM i IRQ6 przez PIC 8259. Komendy wysyła skrypt w kolejności BIOS-u INT 13h; dyskietka 360 KB jest symulowana w pamięci.";
    public override long ClockHz => CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("cylinder", "Cylinder (Seek, Read/Write Data)", DemoParameterKind.Number, 10, 0, 39),
        new("sector", "Numer sektora (R)", DemoParameterKind.Number, 1, 1, 9),
        new("seek", "Seek na cylinder", DemoParameterKind.Action, 0),
        new("read", "Read Data (Seek, DMA kanał 2 → RAM 1000h)", DemoParameterKind.Action, 0),
        new("write", "Write Data (Seek, RAM 2000h → DMA kanał 2)", DemoParameterKind.Action, 0),
        new("format", "Format Track (Seek, tabela CHRN z RAM 2000h)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("phases", "Specify/Sense i fazy MSR", "MSR pokazuje fazę komendy (RQM+CB), wyniku (RQM+DIO+CB) i spoczynku; Specify nie ma fazy wyniku, Sense Drive Status zwraca ST3, Sense Interrupt po resecie — zmianę gotowości.",
            ParameterKeys: []),
        new("seek", "Seek i Recalibrate", "Ruch głowicy kończy się IRQ6 w PIC (INTA → wektor 0Eh), a Sense Interrupt zwraca ST0 = 20h (SE) i bieżący cylinder.",
            ParameterKeys: ["cylinder", "seek"]),
        new("readId", "Read ID", "Pierwszy identyfikator sektora pod głowicą: ST0..ST2 i C, H, R, N.",
            ParameterKeys: []),
        new("read", "Read Data przez DMA", "BIOS programuje kanał 2 8237 (tryb 46h, adres 1000h, licznik 511); FDC przesyła sektor do RAM, TC na ostatnim bajcie kończy komendę, potem IRQ6.",
            ParameterKeys: ["cylinder", "sector", "read"]),
        new("write", "Write Data przez DMA", "Kanał 2 w trybie 4Ah czyta 512 B z RAM 2000h i podaje je FDC; po TC sektor trafia na dyskietkę i przychodzi IRQ6.",
            ParameterKeys: ["cylinder", "sector", "write"]),
        new("format", "Format Track przez DMA", "Komenda 4Dh: kanał 2 (tryb 4Ah) podaje 4 bajty C, H, R, N na sektor (9 × 4 = 36 B), FDC wypełnia sektory bajtem D = F6h, TC po ostatnim bajcie tabeli, potem IRQ6.",
            ParameterKeys: ["cylinder", "format"]),
        new("errors", "Błędy: brak dyskietki, brak sektora, zabezpieczenie", "Napęd bez dyskietki daje NR, nieistniejący sektor ND, zapis na zabezpieczoną dyskietkę NW, a zamaskowany kanał DMA — przepełnienie (OR).",
            ParameterKeys: ["cylinder", "sector", "read"]),
    ];

    protected override void OnReset() => _rig = FdcRig.Ready(CurrentScenario?.Id == "errors" ? null : new PatternDisk(writable: true));
    protected override void OnStep(long cycles) => _rig.Fdc.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (value == 0) return;
        var cylinder = (byte)(int)Values["cylinder"];
        var sector = (byte)(int)Values["sector"];
        if (key == "seek")
        {
            _last = _rig.Seek(0, cylinder);
            Record("FDC", $"Seek C={cylinder}: ST0={_last[0]:X2} PCN={_last[1]:X2}");
        }
        else if (key == "read")
        {
            _rig.Seek(0, cylinder);
            _rig.ProgramDma(DmaModeRead, ReadBuffer, SectorSize - 1);
            _last = _rig.Command(0x46, 0x00, cylinder, 0, sector, 2, sector, 0x1B, 0xFF);
            Record("FDC", $"Read Data: ST0={_last[0]:X2} ST1={_last[1]:X2} ST2={_last[2]:X2}");
            RecordTrace();
        }
        else if (key == "format")
        {
            _rig.Seek(0, cylinder);
            _rig.WriteFormatTable(cylinder);
            _rig.ProgramDma(DmaModeWrite, WriteBuffer, FormatTableLength - 1);
            _last = _rig.Command(0x4D, 0x00, 2, TrackSectors, 0x54, 0xF6);
            Record("FDC", $"Format Track C={cylinder}: ST0={_last[0]:X2} ST1={_last[1]:X2} ST2={_last[2]:X2}");
            RecordTrace();
        }
        else if (key == "write")
        {
            _rig.Seek(0, cylinder);
            for (var i = 0; i < SectorSize; i++) _rig.Ram[WriteBuffer + i] = (byte)(0xA5 ^ i);
            _rig.ProgramDma(DmaModeWrite, WriteBuffer, SectorSize - 1);
            _last = _rig.Command(0x45, 0x00, cylinder, 0, sector, 2, sector, 0x1B, 0xFF);
            Record("FDC", $"Write Data: ST0={_last[0]:X2} ST1={_last[1]:X2} ST2={_last[2]:X2}");
            RecordTrace();
        }
    }

    private void RecordTrace()
    {
        foreach (var entry in _rig.Trace) Record(entry == "TC" ? "DMA" : "PIC", entry == "TC" ? "DMA kanał 2: TC" : "IRQ6 → PIC");
        _rig.Trace.Clear();
        if (_rig.ServiceIrq() is { } vector) Record("PIC", $"INTA → wektor {vector:X2}, EOI");
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "phases" => PhasesChecks(cancellationToken),
        "seek" => SeekChecks(cancellationToken),
        "readId" => ReadIdChecks(cancellationToken),
        "read" => ReadChecks(cancellationToken),
        "write" => WriteChecks(cancellationToken),
        "format" => FormatChecks(cancellationToken),
        "errors" => ErrorChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> PhasesChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var specify = FdcRig.Ready(null);
        specify.Send(0x03, 0xAF, 0x02);
        var msrAfterSpecify = specify.Msr;
        var specifyResult = specify.Drain();
        yield return DemoCheck.True("Specify: brak fazy wyniku, MSR = 0x80 (RQM)", msrAfterSpecify == 0x80 && specifyResult.Count == 0, "MSR 80, wynik 0 B", $"MSR {msrAfterSpecify:X2}, wynik {specifyResult.Count} B");

        cancellationToken.ThrowIfCancellationRequested();
        var status = FdcRig.Ready(null);
        status.Send(0x04);
        var msrCommand = status.Msr;
        status.Send(0x00);
        var msrResult = status.Msr;
        var st3Bare = status.Drain();
        yield return DemoCheck.True("Fazy MSR: komenda 0x90 (RQM+CB), wynik 0xD0 (RQM+DIO+CB)", msrCommand == 0x90 && msrResult == 0xD0, "90 / D0", $"{msrCommand:X2} / {msrResult:X2}");
        yield return DemoCheck.True("Sense Drive Status bez dyskietki: ST3 = 0x10 (T0, brak RDY)", st3Bare.Count == 1 && st3Bare[0] == 0x10, "10", Hex(st3Bare));

        cancellationToken.ThrowIfCancellationRequested();
        var st3Disk = FdcRig.Ready(new PatternDisk(writable: true)).Command(0x04, 0x00);
        yield return DemoCheck.True("Sense Drive Status z dyskietką dwustronną: ST3 = 0x38 (TS+RDY+T0)", st3Disk.Length == 1 && st3Disk[0] == 0x38, "38", Hex(st3Disk));

        cancellationToken.ThrowIfCancellationRequested();
        var fresh = new FdcRig();
        var resetSense = fresh.SenseInterrupt();
        yield return DemoCheck.True("Sense Interrupt po resecie: ST0 = 0xC0 (zmiana gotowości), PCN = 0", resetSense.SequenceEqual(new byte[] { 0xC0, 0 }), "C0 00", Hex(resetSense));

        cancellationToken.ThrowIfCancellationRequested();
        var invalid = FdcRig.Ready(null).Command(0x00);
        yield return DemoCheck.True("Nieznana komenda: jeden bajt wyniku ST0 = 0x80", invalid.SequenceEqual(new byte[] { 0x80 }), "80", Hex(invalid));
    }

    private static IEnumerable<DemoCheck> SeekChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var seekRig = FdcRig.Ready(new PatternDisk(writable: false));
        var seek = seekRig.Seek(0, 10);
        yield return DemoCheck.True("Seek do cylindra 10: ST0 = 0x20 (SE), PCN = 10", seek.SequenceEqual(new byte[] { 0x20, 10 }), "20 0A", Hex(seek));

        cancellationToken.ThrowIfCancellationRequested();
        var recalRig = FdcRig.Ready(new PatternDisk(writable: false));
        recalRig.Seek(0, 10);
        var recal = recalRig.Recalibrate(0);
        yield return DemoCheck.True("Recalibrate z cylindra 10: ST0 = 0x20, PCN = 0", recal.SequenceEqual(new byte[] { 0x20, 0 }), "20 00", Hex(recal));

        cancellationToken.ThrowIfCancellationRequested();
        var irqRig = FdcRig.Ready(new PatternDisk(writable: false));
        irqRig.Seek(0, 7);
        yield return DemoCheck.Equal("Jedna komenda wykonawcza = jedno IRQ", 1, irqRig.Irqs);
        var inService = irqRig.Pic.InServiceRegister;
        yield return DemoCheck.True("Seek: IRQ6 przez PIC → INTA wektor 0Eh, po EOI ISR = 0", irqRig.LastVector == 0x0E && inService == 0, "wektor 0E, ISR 00", $"wektor {irqRig.LastVector:X2}, ISR {inService:X2}");
    }

    private static IEnumerable<DemoCheck> ReadIdChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var readId = FdcRig.Ready(new PatternDisk(writable: false)).Command(0x0A, 0x00);
        yield return DemoCheck.True("Read ID: ST0..ST2 = 00 00 00, CHRN = 00 00 01 02", readId.SequenceEqual(new byte[] { 0, 0, 0, 0, 0, 1, 2 }), "00 00 00 00 00 01 02", Hex(readId));
    }

    private static IEnumerable<DemoCheck> ReadChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = FdcRig.Ready(new PatternDisk(writable: false));
        data.Seek(0, 3);
        Array.Fill(data.Ram, (byte)0xEE);
        data.ProgramDma(DmaModeRead, ReadBuffer, SectorSize - 1);
        // EOT = 9: komendę po pierwszym sektorze kończy wyłącznie TC z 8237 (licznik 511 → 512 bajtów).
        data.Send(0x46, 0x04, 3, 1, 5, 2, 9, 0x1B, 0xFF);
        var msrExecution = data.Msr;
        var irqInExecution = data.Irq6Pending;
        data.Settle();
        var irqAfter = data.Irq6Pending;
        var vector = data.ServiceIrq();
        var dataResult = data.Drain();
        var (address, count) = data.Channel2();
        var dmaStatus = data.Dma.In(8);
        var received = data.Ram.AsSpan(ReadBuffer, SectorSize).ToArray();
        yield return DemoCheck.True("Read Data: w fazie wykonania MSR = 0x10 (CB, bez RQM)", msrExecution == 0x10, "10", $"{msrExecution:X2}");
        yield return DemoCheck.True("Read Data: RAM 1000h–11FFh (kanał 2) == wzorzec sektora C=3 H=1 R=5", received.SequenceEqual(ExpectedSector(3, 1, 5)), $"{SectorSize} B wzorca", received.SequenceEqual(ExpectedSector(3, 1, 5)) ? $"{SectorSize} B wzorca" : "inne bajty");
        yield return DemoCheck.True("Read Data: ST0..ST2 = 04 00 00", dataResult.Count >= 3 && dataResult[0] == 0x04 && dataResult[1] == 0 && dataResult[2] == 0, "04 00 00", Hex(dataResult.Take(3)));
        yield return DemoCheck.True("TC kanału 2: status 8237 = 04, adres 1200h, licznik FFFFh", (dmaStatus & 0x0F) == 0x04 && address == 0x1200 && count == 0xFFFF, "04, 1200, FFFF", $"{dmaStatus & 0x0F:X2}, {address:X4}, {count:X4}");
        yield return DemoCheck.True("TC kończy Read Data po 512 B mimo EOT = 9 (RAM 1200h nietknięty)", data.Ram[ReadBuffer + SectorSize] == 0xEE, "EE", $"{data.Ram[ReadBuffer + SectorSize]:X2}");
        yield return DemoCheck.True("Kolejność: TC (ostatni bajt DMA), potem IRQ6; w fazie wykonania IRR6 = 0; INTA → wektor 0Eh",
            data.Trace.SequenceEqual(["TC", "IRQ6"]) && !irqInExecution && irqAfter && vector == 0x0E,
            "TC, IRQ6; IRR6 0→1; 0E", $"{string.Join(", ", data.Trace)}; IRR6 {(irqInExecution ? 1 : 0)}→{(irqAfter ? 1 : 0)}; {vector:X2}");
    }

    private static IEnumerable<DemoCheck> WriteChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var disk = new PatternDisk(writable: true);
        var writeRig = FdcRig.Ready(disk);
        writeRig.Seek(0, 3);
        var source = Enumerable.Range(0, SectorSize).Select(static i => (byte)(0xA5 ^ i)).ToArray();
        source.CopyTo(writeRig.Ram, WriteBuffer);
        writeRig.ProgramDma(DmaModeWrite, WriteBuffer, SectorSize - 1);
        var written = writeRig.Command(0x45, 0x00, 3, 0, 5, 2, 5, 0x1B, 0xFF);
        var vector = writeRig.ServiceIrq();
        var (address, _) = writeRig.Channel2();
        yield return DemoCheck.True("Write Data: ST0..ST2 = 00 00 00", written.Length >= 3 && written[0] == 0 && written[1] == 0 && written[2] == 0, "00 00 00", Hex(written.Take(3)));
        yield return DemoCheck.True("Write Data: sektor na dyskietce == 512 B z RAM 2000h (kanał 2)", disk.ReadSector(3, 0, 5).ToArray().SequenceEqual(source), $"{SectorSize} B z RAM", "porównanie z dyskietką");
        yield return DemoCheck.True("Write Data: TC po 512 B (adres 2200h), potem IRQ6 → wektor 0Eh",
            writeRig.Trace.SequenceEqual(["TC", "IRQ6"]) && address == 0x2200 && vector == 0x0E,
            "TC, IRQ6; 2200; 0E", $"{string.Join(", ", writeRig.Trace)}; {address:X4}; {vector:X2}");
    }

    private static IEnumerable<DemoCheck> FormatChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var disk = new PatternDisk(writable: true);
        var rig = FdcRig.Ready(disk);
        rig.Seek(0, 5);
        rig.WriteFormatTable(5);
        rig.ProgramDma(DmaModeWrite, WriteBuffer, FormatTableLength - 1);
        var result = rig.Command(0x4D, 0x00, 2, TrackSectors, 0x54, 0xF6);
        var vector = rig.ServiceIrq();
        var (address, count) = rig.Channel2();
        yield return DemoCheck.True("Format Track: ST0..ST2 = 00 00 00", result.Length >= 3 && result[0] == 0 && result[1] == 0 && result[2] == 0, "00 00 00", Hex(result.Take(3)));
        yield return DemoCheck.True("Format Track: 9 sektorów toru 5 wypełnionych bajtem F6h", Enumerable.Range(1, Geometry.SectorsPerTrack).All(r => disk.ReadSector(5, 0, r).ToArray().All(static b => b == 0xF6)),
            "9 × 512 B = F6h", "porównanie z dyskietką");
        yield return DemoCheck.True("Format Track: inne tory nietknięte", disk.ReadSector(4, 0, 1).ToArray().SequenceEqual(ExpectedSector(4, 0, 1)) && disk.ReadSector(5, 1, 1).ToArray().SequenceEqual(ExpectedSector(5, 1, 1)), "tor 4 i druga strona toru 5 bez zmian", "porównanie z dyskietką");
        yield return DemoCheck.True("Format Track: DMA pobiera 36 B tabeli CHRN, TC, potem IRQ6 → wektor 0Eh",
            rig.Trace.SequenceEqual(["TC", "IRQ6"]) && address == WriteBuffer + 36 && count == 0xFFFF && vector == 0x0E,
            "TC, IRQ6; 2024; FFFF; 0E", $"{string.Join(", ", rig.Trace)}; {address:X4}; {count:X4}; {vector:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var locked = FdcRig.Ready(new PatternDisk(writable: false));
        locked.Seek(0, 5);
        locked.WriteFormatTable(5);
        locked.ProgramDma(DmaModeWrite, WriteBuffer, FormatTableLength - 1);
        var denied = locked.Command(0x4D, 0x00, 2, TrackSectors, 0x54, 0xF6);
        yield return DemoCheck.True("Format zabezpieczonej dyskietki: ST1 = 0x02 (NW)", denied.Length >= 2 && denied[0] == 0x40 && denied[1] == 0x02, "40 02", Hex(denied.Take(2)));
    }

    private static IEnumerable<DemoCheck> ErrorChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var noDisk = FdcRig.Ready(null).Command(0x46, 0x01, 0, 0, 1, 2, 1, 0x1B, 0xFF);
        yield return DemoCheck.True("Read Data bez dyskietki: ST0 NR (bit 3) = 1, IC = 01", noDisk.Length >= 1 && (noDisk[0] & 0x08) != 0 && (noDisk[0] & 0x40) != 0, "ST0 = 49 (NR+IC)", Hex(noDisk.Take(3)));

        cancellationToken.ThrowIfCancellationRequested();
        var notFound = FdcRig.Ready(new PatternDisk(writable: false));
        notFound.Seek(0, 3);
        var missing = notFound.Command(0x46, 0x00, 3, 0, 42, 2, 42, 0x1B, 0xFF);
        yield return DemoCheck.True("Sektor nie znaleziony (R=42): ST0 = 0x40 (IC), ST1 = 0x04 (ND)", missing.Length >= 2 && missing[0] == 0x40 && missing[1] == 0x04, "40 04", Hex(missing.Take(2)));

        cancellationToken.ThrowIfCancellationRequested();
        var protectedRig = FdcRig.Ready(new PatternDisk(writable: false));
        protectedRig.Seek(0, 3);
        var protectedWrite = protectedRig.Command(0x45, 0x00, 3, 0, 5, 2, 5, 0x1B, 0xFF);
        yield return DemoCheck.True("Zapis na zabezpieczonej dyskietce: ST1 = 0x02 (NW)", protectedWrite.Length >= 2 && protectedWrite[0] == 0x40 && protectedWrite[1] == 0x02, "40 02", Hex(protectedWrite.Take(2)));

        cancellationToken.ThrowIfCancellationRequested();
        var maskedRig = FdcRig.Ready(new PatternDisk(writable: false));
        maskedRig.Seek(0, 3);
        // Kanał 2 nie zaprogramowany: po resecie 8237 wszystkie kanały są zamaskowane, więc FDC nie oddaje bajtu.
        var overrun = maskedRig.Command(0x46, 0x00, 3, 0, 5, 2, 5, 0x1B, 0xFF);
        yield return DemoCheck.True("Read Data przy zamaskowanym kanale 2: ST0 = 0x40, ST1 = 0x10 (OR)", overrun.Length >= 2 && overrun[0] == 0x40 && overrun[1] == 0x10, "40 10", Hex(overrun.Take(2)));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var (address, count) = _rig.Channel2();
        return
        [
            new("MSR", 4, _rig.Fdc.In(4), $"{_rig.Fdc.In(4):X2}"),
            new("ST0", 0, At(0)),
            new("ST1", 1, At(1)),
            new("ST2", 2, At(2)),
            new("DMA2 adres", 4, (byte)address, $"{address:X4}"),
            new("DMA2 licznik", 5, (byte)count, $"{count:X4}"),
            new("IRR", 0x20, _rig.Pic.RequestRegister, $"{_rig.Pic.RequestRegister:X2}"),
        ];
    }

    protected override string? ReadText() => _last.Length == 0 ? null : $"ostatni wynik: {Hex(_last)}";

    private byte At(int index) => index < _last.Length ? _last[index] : (byte)0;

    private static byte PatternByte(int offset) => (byte)(offset * 31 + 7);

    private static byte[] ExpectedSector(int cylinder, int head, int sector)
    {
        var start = ((cylinder * Geometry.Sides + head) * Geometry.SectorsPerTrack + sector - Geometry.FirstSector) * SectorSize;
        return Enumerable.Range(start, SectorSize).Select(static offset => PatternByte(offset)).ToArray();
    }

    private static string Hex(IEnumerable<byte> bytes) => Convert.ToHexString(bytes.ToArray());

    /// <summary>Symulowane medium: dyskietka 360 KB w pamięci, bajt o przesunięciu i = (i×31+7) mod 256; zabezpieczenie przed zapisem jako flaga.</summary>
    private sealed class PatternDisk(bool writable) : IDiskImage
    {
        private readonly byte[] _contents = Enumerable.Range(0, Geometry.Tracks * Geometry.Sides * Geometry.SectorsPerTrack * Geometry.SectorSize).Select(PatternByte).ToArray();

        public int Tracks => Geometry.Tracks;
        public int Sides => Geometry.Sides;
        public int SectorsPerTrack => Geometry.SectorsPerTrack;
        public int SectorSize => Geometry.SectorSize;
        public bool IsWritable => writable;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _contents.AsMemory(Offset(track, side, sector), SectorSize);
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(_contents.AsSpan(Offset(track, side, sector), SectorSize));
        private int Offset(int track, int side, int sector) => ((track * Sides + side) * SectorsPerTrack + sector - 1) * SectorSize;
    }

    /// <summary>
    /// Kontroler jak w PC/XT: FDC na prawdziwym kanale 2 DMA 8237 (64 KiB RAM, strona 0, wzorzec PcBus.FloppyDma) i IRQ6 do PIC 8259
    /// zainicjowanego jak w BIOS-ie (ICW1 13h, ICW2 08h, ICW4 09h). IRQ z FDC to zbocze zatrzaskiwane w IRR (jak w PcBus); INTA kasuje IRR.
    /// </summary>
    private sealed class FdcRig : IFdcDma
    {
        public FdcRig()
        {
            Pic.Out(0x20, 0x13); Pic.Out(0x21, 0x08); Pic.Out(0x21, 0x09);
            Fdc = new Fdc765(this, () => { Irqs++; Trace.Add("IRQ6"); Pic.RequestIrq(6); }, CpuClockHz);
            Fdc.Out(2, 0x00); Fdc.Out(2, 0x0C); // reset, potem silnik, DMA i IRQ włączone; reset kończy się przerwaniami zmiany gotowości (po zasileniu DOR = 0Ch)
        }

        public Fdc765 Fdc { get; }
        public Dma8237 Dma { get; } = new();
        public Pic8259 Pic { get; } = new();
        public byte[] Ram { get; } = new byte[0x10000];
        public int Irqs { get; private set; }
        /// <summary>Kolejność zdarzeń linii: "TC" (ostatni bajt kanału 2) i "IRQ6".</summary>
        public List<string> Trace { get; } = [];
        public byte? LastVector { get; private set; }
        public byte Msr => Fdc.In(4);
        public bool Irq6Pending => (Pic.RequestRegister & 0x40) != 0;

        /// <summary>Nowy kontroler po resecie: przerwania resetu odebrane (Sense Interrupt, INTA, EOI), opcjonalny nośnik w napędzie 0.</summary>
        public static FdcRig Ready(IDiskImage? image)
        {
            var rig = new FdcRig();
            rig.Drain(consumeInterrupts: true);
            rig.ServiceIrq();
            rig.Irqs = 0;
            rig.Trace.Clear();
            if (image is not null)
            {
                rig.Fdc.QueueMedia(0, image);
                rig.Fdc.Advance(1);
            }
            return rig;
        }

        bool IFdcDma.Write(byte value, out bool terminalCount)
        {
            if (!Dma.TryNextAddress(2, out var address, out terminalCount)) return false;
            Ram[address] = value;
            if (terminalCount) Trace.Add("TC");
            return true;
        }

        bool IFdcDma.Read(out byte value, out bool terminalCount)
        {
            value = 0;
            if (!Dma.TryNextAddress(2, out var address, out terminalCount)) return false;
            value = Ram[address];
            if (terminalCount) Trace.Add("TC");
            return true;
        }

        /// <summary>Kanał 2 jak BIOS: maska, flip-flop, tryb, adres, licznik N−1, odmaskowanie. Zaczyna nowy zapis kolejności TC/IRQ6.</summary>
        public void ProgramDma(byte mode, ushort address, ushort count)
        {
            Trace.Clear();
            Dma.Out(0x0A, 0x06);
            Dma.Out(0x0C, 0);
            Dma.Out(0x0B, mode);
            Dma.Out(4, (byte)address); Dma.Out(4, (byte)(address >> 8));
            Dma.Out(5, (byte)count); Dma.Out(5, (byte)(count >> 8));
            Dma.Out(0x0A, 0x02);
        }

        /// <summary>Bieżący adres i licznik kanału 2 odczytane portami 04h/05h (flip-flop kasowany przed odczytem).</summary>
        public (ushort Address, ushort Count) Channel2()
        {
            Dma.Out(0x0C, 0);
            var address = (ushort)(Dma.In(4) | Dma.In(4) << 8);
            var count = (ushort)(Dma.In(5) | Dma.In(5) << 8);
            return (address, count);
        }

        /// <summary>INTA i niespecyficzne EOI jak procedura INT 0Eh BIOS-u; null, gdy PIC nie ma zgłoszenia.</summary>
        public byte? ServiceIrq()
        {
            if (!Pic.TryAcknowledge(out var vector)) return null;
            Pic.Out(0x20, 0x20);
            return LastVector = vector;
        }

        public void Send(params byte[] bytes)
        {
            foreach (var value in bytes) Fdc.Out(5, value);
        }

        /// <summary>Tabela dla Format Track: dla każdego sektora 4 bajty C, H, R, N (N=2 → 512 B) w RAM pod <see cref="WriteBuffer"/>.</summary>
        public void WriteFormatTable(int cylinder)
        {
            for (var sector = 1; sector <= Geometry.SectorsPerTrack; sector++)
            {
                var offset = WriteBuffer + (sector - 1) * 4;
                Ram[offset] = (byte)cylinder; Ram[offset + 1] = 0; Ram[offset + 2] = (byte)sector; Ram[offset + 3] = 2;
            }
        }

        public void Settle() => Fdc.Advance(2_000_000);

        public List<byte> Drain(bool consumeInterrupts = false)
        {
            var result = new List<byte>();
            while ((Fdc.In(4) & 0x40) != 0) result.Add(Fdc.In(5));
            if (consumeInterrupts)
            {
                // Po resecie kolejka zawiera wpisy zmiany gotowości (2 B każdy); kończymy na pustej odpowiedzi (0x80).
                var sense = SenseInterrupt();
                while (sense.Length == 2) sense = SenseInterrupt();
            }
            return result;
        }

        public byte[] Command(params byte[] bytes)
        {
            Send(bytes);
            Settle();
            return Drain().ToArray();
        }

        public byte[] SenseInterrupt()
        {
            Send(0x08);
            return Drain().ToArray();
        }

        /// <summary>Seek jak BIOS: komenda, czekanie na IRQ6 (INTA + EOI), potem Sense Interrupt.</summary>
        public byte[] Seek(int drive, byte cylinder)
        {
            Send(0x0F, (byte)drive, cylinder);
            Settle();
            ServiceIrq();
            return SenseInterrupt();
        }

        public byte[] Recalibrate(int drive)
        {
            Send(0x07, (byte)drive);
            Settle();
            ServiceIrq();
            return SenseInterrupt();
        }
    }
}
