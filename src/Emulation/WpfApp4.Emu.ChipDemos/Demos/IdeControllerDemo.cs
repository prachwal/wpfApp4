using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Dwa kontrolery dysku na małym obrazie w pamięci (20 cylindrów × 4 głowice × 17 sektorów): AT (<see cref="Wd1003Controller"/>, 16-bitowy PIO, IRQ14)
/// i XT-IDE (<see cref="XtIdeController"/>, 8-bitowy, rejestry 300h–30Eh z zamienionymi A0/A3, bez IRQ). Skrypt programuje rejestry task file jak BIOS
/// i sprawdza IDENTIFY, READ/WRITE SECTORS (CHS i LBA), wielosektorowe przesyły, bity statusu (BSY, DRDY, DRQ, ERR) oraz błędy IDNF i ABRT.
/// </summary>
public sealed class IdeControllerDemo : ChipDemo
{
    private const long CpuHz = 4_772_727;
    private const byte StDrq = 0x08, StErr = 0x01, StBsy = 0x80, ErrAbort = 0x04, ErrIdnf = 0x10;

    private IdeHost _host = new AtHost();
    private string _last = "";

    public override string Id => "pc.ide";
    public override string Chip => "WD1003 / XT-IDE";
    public override string Group => "IBM PC";
    public override string Title => "Dysk AT (WD1003) i XT-IDE — komendy ATA";
    public override string Description => "Kontroler dysku AT i XT-IDE na obrazie w pamięci: IDENTIFY DRIVE, READ/WRITE SECTORS w CHS i LBA, wielosektorowe przesyły, status BSY/DRDY/DRQ/ERR, błędy IDNF i ABRT oraz IRQ14 (AT). Rejestry task file programuje skrypt jak BIOS.";
    public override long ClockHz => CpuHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("controller", "Kontroler", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "AT: WD1003 (1F0h, 16 bitów)"), new(1, "XT-IDE (300h, 8 bitów)")]),
        new("cylinder", "Cylinder", DemoParameterKind.Number, 3, 0, 40),
        new("head", "Głowica", DemoParameterKind.Number, 2, 0, 3),
        new("sector", "Sektor (od 1)", DemoParameterKind.Number, 5, 1, 17),
        new("count", "Liczba sektorów", DemoParameterKind.Number, 1, 1, 4),
        new("identify", "IDENTIFY DRIVE", DemoParameterKind.Action, 0),
        new("read", "READ SECTORS", DemoParameterKind.Action, 0),
        new("write", "WRITE SECTORS", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("at-wd1003", "AT: WD1003 — CHS, LBA, IRQ14, BSY", "Task file 1F0h–1F7h: IDENTIFY, odczyt i zapis CHS/LBA, BSY między sektorami, IRQ14 i jego blokada przez nIEN, brak napędu slave, błędy IDNF/ABRT, reset programowy.",
            Preset: new Dictionary<string, double> { ["controller"] = 0 }, ParameterKeys: ["cylinder", "head", "sector", "count", "identify", "read", "write"]),
        new("xt-ide", "XT-IDE — rejestry z zamienionymi A0/A3", "Rejestry ATA pod 300h–30Eh (np. status 30Eh, błąd 308h), transfer bajtami 300h/301h, IDENTIFY, odczyt i zapis, błąd IDNF dla złego adresu i ABRT dla nieznanej komendy.",
            Preset: new Dictionary<string, double> { ["controller"] = 1 }, ParameterKeys: ["cylinder", "head", "sector", "count", "identify", "read", "write"]),
    ];

    protected override void OnReset()
    {
        _host = Values["controller"] == 0 ? new AtHost() : new XtHost();
        _host.Disk.ReadOnly = false;
        _last = "";
    }

    protected override void OnStep(long cycles) => _host.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "controller")
        {
            OnReset();
            Record("IDE", $"kontroler: {_host.Name}");
            return;
        }

        if (value == 0 || key is "cylinder" or "head" or "sector" or "count") return;
        var values = Values;
        var (c, h, s, n) = ((int)values["cylinder"], (int)values["head"], (int)values["sector"], (int)values["count"]);
        switch (key)
        {
            case "identify":
            {
                _host.Setup(0, 0, 1, 1);
                _host.Command(0xEC);
                var words = _host.ReadWords(256);
                _last = $"IDENTIFY: {words[1]} cyl, {words[3]} głowic, {words[6]} sekt./ścieżkę, {words[60] | words[61] << 16} sektorów";
                break;
            }
            case "read":
            {
                _host.Setup(c, h, s, n);
                _host.Command(0x20);
                var status = _host.Status;
                var data = (status & StErr) != 0 ? Array.Empty<byte>() : _host.ReadSectors(n);
                _last = (status & StErr) != 0 ? $"READ: błąd, ERROR={_host.Error:X2}" : $"READ {n} sektorów od C{c} H{h} S{s}: {data.Length} B, pierwszy bajt {data[0]:X2}";
                break;
            }
            case "write":
            {
                _host.Setup(c, h, s, n);
                _host.Command(0x30);
                if ((_host.Status & StErr) != 0) { _last = $"WRITE: błąd, ERROR={_host.Error:X2}"; break; }
                _host.WriteSectors(Enumerable.Range(0, n * 512).Select(static i => (byte)(0xC3 ^ i)).ToArray());
                _last = $"WRITE {n} sektorów do C{c} H{h} S{s}: STATUS={_host.Status:X2}";
                break;
            }
        }

        Record("IDE", _last);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "at-wd1003" => AtChecks(cancellationToken),
        "xt-ide" => CommonChecks(new XtHost(), "XT-IDE", cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> AtChecks(CancellationToken cancellationToken)
    {
        var host = new AtHost();
        foreach (var check in CommonChecks(host, "AT", cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        var irqs = new AtHost();
        irqs.Setup(0, 0, 1, 1);
        var before = irqs.Irqs;
        irqs.Command(0x20);
        yield return DemoCheck.True("READ SECTORS zgłasza IRQ14 (blok z DRQ gotowy)", irqs.Irqs == before + 1, "+1", $"{irqs.Irqs - before:+0;-0;0}");
        irqs.Control(0x02); // nIEN = 1
        irqs.ReadWords(256);
        var masked = irqs.Irqs;
        irqs.Setup(0, 0, 2, 1);
        irqs.Command(0x20);
        yield return DemoCheck.True("nIEN (3F6h bit 1) blokuje IRQ14, status nadal ma DRQ", irqs.Irqs == masked && (irqs.Status & StDrq) != 0, "bez nowego IRQ, DRQ", $"IRQ {irqs.Irqs - masked:+0;-0;0}, status {irqs.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var bsy = new AtHost();
        bsy.Setup(0, 0, 1, 2);
        bsy.Command(0x20);
        for (var i = 0; i < 256; i++) bsy.ReadWord();
        var between = bsy.Status;
        bsy.Advance(1);
        bsy.Advance(2_000);
        yield return DemoCheck.True("Odczyt 2 sektorów: po pierwszym BSY (bez DRQ), po 2000 cyklach DRQ i drugi IRQ14", (between & StBsy) != 0 && (between & StDrq) == 0 && (bsy.Status & StDrq) != 0 && bsy.Irqs == 2, "BSY → DRQ, 2 IRQ", $"{between:X2} → {bsy.Status:X2}, IRQ {bsy.Irqs}");

        cancellationToken.ThrowIfCancellationRequested();
        var slave = new AtHost();
        slave.Out(0x1F6, 0xB0); // drugi napęd
        yield return DemoCheck.True("Slave (1F6h bit 4) bez dysku: status 00", slave.Status == 0, "00", $"{slave.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var lba = new AtHost();
        lba.Out(0x1F6, 0xE0); lba.Out(0x1F2, 1); lba.Out(0x1F3, 100); lba.Out(0x1F4, 0); lba.Out(0x1F5, 0);
        lba.Command(0x20);
        yield return DemoCheck.True("Tryb LBA (1F6h bit 6): LBA 100 zwraca sektor 100", lba.ReadWords(256).SequenceEqual(IdeHost.PatternWords(100)), "wzorzec LBA 100", "porównanie 256 słów");

        cancellationToken.ThrowIfCancellationRequested();
        var geometry = new AtHost();
        geometry.Out(0x1F6, 0xA1); geometry.Out(0x1F2, 17);
        geometry.Command(0x91); // INITIALIZE DEVICE PARAMETERS: 2 głowice
        geometry.Setup(0, 3, 1, 1);
        geometry.Command(0x20);
        yield return DemoCheck.True("INITIALIZE DEVICE PARAMETERS (2 głowice): odczyt głowicy 3 → IDNF", (geometry.Status & StErr) != 0 && (geometry.Error & ErrIdnf) != 0, "ERR, IDNF", $"{geometry.Status:X2}, {geometry.Error:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var reset = new AtHost();
        reset.Control(0x04);
        yield return DemoCheck.True("Reset programowy (3F6h bit 2): rejestr błędów = 01 (diagnostyka OK)", reset.Error == 0x01, "01", $"{reset.Error:X2}");
    }

    private static IEnumerable<DemoCheck> CommonChecks(IdeHost host, string label, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        host.Setup(0, 0, 1, 1);
        host.Command(0xEC);
        var statusIdentify = host.Status;
        var identify = host.ReadWords(256);
        yield return DemoCheck.True($"{label}: IDENTIFY ustawia DRQ bez ERR", (statusIdentify & (StDrq | StErr)) == StDrq, "DRQ, bez ERR", $"{statusIdentify:X2}");
        yield return DemoCheck.True($"{label}: IDENTIFY podaje geometrię 20/4/17 i 1360 sektorów", identify[1] == 20 && identify[3] == 4 && identify[6] == 17 && (identify[60] | identify[61] << 16) == 1360, "20, 4, 17, 1360", $"{identify[1]}, {identify[3]}, {identify[6]}, {identify[60] | identify[61] << 16}");

        cancellationToken.ThrowIfCancellationRequested();
        host.Setup(3, 2, 5, 1);
        host.Command(0x20);
        var lba = ((3 * 4) + 2) * 17 + 4;
        yield return DemoCheck.True($"{label}: READ CHS (3, 2, 5) = LBA {lba}", host.ReadSectors(1).SequenceEqual(IdeHost.Pattern(lba)), $"wzorzec LBA {lba}", "porównanie 512 B");
        yield return DemoCheck.True($"{label}: po odczycie status bez DRQ i ERR", (host.Status & (StDrq | StErr)) == 0, "bez DRQ/ERR", $"{host.Status:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var payload = Enumerable.Range(0, 512).Select(static i => (byte)(0x5A ^ (i * 3))).ToArray();
        host.Setup(5, 1, 7, 1);
        host.Command(0x30);
        var writeStatus = host.Status;
        host.WriteSectors(payload);
        var wlba = ((5 * 4) + 1) * 17 + 6;
        yield return DemoCheck.True($"{label}: WRITE SECTORS żąda danych (DRQ) i zapisuje sektor na obraz", (writeStatus & StDrq) != 0 && host.Disk.Read(wlba).SequenceEqual(payload), "DRQ, 512 B na obrazie", $"{writeStatus:X2}");
        host.Setup(5, 1, 7, 1);
        host.Command(0x20);
        yield return DemoCheck.True($"{label}: odczyt po zapisie zwraca te same bajty", host.ReadSectors(1).SequenceEqual(payload), "512 B", "porównanie");

        cancellationToken.ThrowIfCancellationRequested();
        host.Setup(0, 0, 16, 3);
        host.Command(0x20);
        var multi = host.ReadSectors(3);
        var contiguous = IdeHost.Pattern(15).Concat(IdeHost.Pattern(16)).Concat(IdeHost.Pattern(17)).ToArray();
        yield return DemoCheck.True($"{label}: 3 sektory od (0, 0, 16) przechodzą przez granicę ścieżki (LBA 15–17)", multi.SequenceEqual(contiguous), "1536 B, LBA 15..17", $"{multi.Length} B");

        cancellationToken.ThrowIfCancellationRequested();
        host.Setup(30, 0, 1, 1);
        host.Command(0x20);
        yield return DemoCheck.True($"{label}: cylinder 30 poza dyskiem → ERR i IDNF (10h)", (host.Status & StErr) != 0 && (host.Error & ErrIdnf) != 0, "ERR, 10", $"{host.Status:X2}, {host.Error:X2}");

        host.Command(0x55);
        yield return DemoCheck.True($"{label}: nieznana komenda → ERR i ABRT (04h)", (host.Status & StErr) != 0 && (host.Error & ErrAbort) != 0, "ERR, 04", $"{host.Status:X2}, {host.Error:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        host.Disk.ReadOnly = true;
        host.Setup(1, 0, 1, 1);
        host.Command(0x30);
        yield return DemoCheck.True($"{label}: zapis na obraz tylko do odczytu → ABRT", (host.Status & StErr) != 0 && (host.Error & ErrAbort) != 0, "ERR, 04", $"{host.Status:X2}, {host.Error:X2}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => _host.Registers();

    protected override string? ReadText() => _last.Length == 0 ? _host.Name : $"{_host.Name}: {_last}";

    /// <summary>Obraz 20×4×17×512 B; bajt sektora LBA = (LBA·13 + offset·7) mod 256. ReadOnly przełącza zabezpieczenie przed zapisem.</summary>
    private sealed class MemImage : IHardDiskImage
    {
        private readonly Dictionary<long, byte[]> _written = [];

        public bool ReadOnly { get; set; }
        public int Cylinders => 20;
        public int Heads => 4;
        public int SectorsPerTrack => 17;
        public long TotalSectors => 20 * 4 * 17;
        public bool IsWritable => !ReadOnly;

        public void ReadSector(long lba, Span<byte> destination) => (_written.TryGetValue(lba, out var data) ? data : IdeHost.Pattern(lba)).CopyTo(destination);

        public void WriteSector(long lba, ReadOnlySpan<byte> source) => _written[lba] = source.ToArray();

        public byte[] Read(long lba) => _written.TryGetValue(lba, out var data) ? data : IdeHost.Pattern(lba);

        public void Dispose()
        {
        }
    }

    private abstract class IdeHost
    {
        public MemImage Disk { get; } = new();
        public int Irqs { get; protected set; }
        public abstract string Name { get; }
        public abstract byte Status { get; }
        public abstract byte Error { get; }

        public static byte[] Pattern(long lba) => Enumerable.Range(0, 512).Select(i => (byte)(lba * 13 + i * 7)).ToArray();

        public static ushort[] PatternWords(long lba)
        {
            var bytes = Pattern(lba);
            return Enumerable.Range(0, 256).Select(i => (ushort)(bytes[i * 2] | bytes[i * 2 + 1] << 8)).ToArray();
        }

        public abstract void Setup(int cylinder, int head, int sector, int count);
        public abstract void Command(byte command);
        public abstract ushort ReadWord();
        public abstract void WriteWord(ushort value);
        public abstract IReadOnlyList<RegisterView> Registers();
        public virtual void Advance(long cycles) { }

        public ushort[] ReadWords(int count)
        {
            var words = new ushort[count];
            for (var i = 0; i < count; i++) words[i] = ReadWord();
            return words;
        }

        /// <summary>Czeka na DRQ (AT daje BSY na ok. 2000 cykli między sektorami wielosektorowego odczytu).</summary>
        protected void WaitDrq()
        {
            for (var i = 0; i < 10 && (Status & StDrq) == 0 && (Status & StErr) == 0; i++) Advance(1_000);
        }

        public byte[] ReadSectors(int count)
        {
            var bytes = new byte[count * 512];
            for (var sector = 0; sector < count; sector++)
            {
                WaitDrq();
                for (var i = 0; i < 256; i++)
                {
                    var word = ReadWord();
                    bytes[sector * 512 + i * 2] = (byte)word;
                    bytes[sector * 512 + i * 2 + 1] = (byte)(word >> 8);
                }
            }

            return bytes;
        }

        public void WriteSectors(byte[] data)
        {
            for (var sector = 0; sector < data.Length / 512; sector++)
            {
                WaitDrq();
                for (var i = 0; i < 256; i++) WriteWord((ushort)(data[sector * 512 + i * 2] | data[sector * 512 + i * 2 + 1] << 8));
            }
        }
    }

    private sealed class AtHost : IdeHost
    {
        private readonly Wd1003Controller _controller;

        public AtHost()
        {
            _controller = new Wd1003Controller(() => Irqs++);
            _controller.QueueMedia(0, Disk);
            _controller.Advance(1);
        }

        public override string Name => "AT WD1003";
        public override byte Status => _controller.In(0x1F7);
        public override byte Error => _controller.In(0x1F1);

        public void Out(ushort port, byte value) => _controller.Out(port, value);

        public void Control(byte value) => _controller.Out(0x3F6, value);

        public override void Setup(int cylinder, int head, int sector, int count)
        {
            _controller.Out(0x1F6, (byte)(0xA0 | head));
            _controller.Out(0x1F2, (byte)count);
            _controller.Out(0x1F3, (byte)sector);
            _controller.Out(0x1F4, (byte)cylinder);
            _controller.Out(0x1F5, (byte)(cylinder >> 8));
        }

        public override void Command(byte command) => _controller.Out(0x1F7, command);
        public override ushort ReadWord() => _controller.InWord(0x1F0);
        public override void WriteWord(ushort value) => _controller.OutWord(0x1F0, value);
        public override void Advance(long cycles) => _controller.Advance(cycles);

        public override IReadOnlyList<RegisterView> Registers() =>
        [
            new("STATUS 1F7", 7, _controller.In(0x1F7)),
            new("ERROR 1F1", 1, _controller.In(0x1F1)),
            new("COUNT 1F2", 2, _controller.In(0x1F2)),
            new("SECTOR 1F3", 3, _controller.In(0x1F3)),
            new("CYL LOW 1F4", 4, _controller.In(0x1F4)),
            new("CYL HIGH 1F5", 5, _controller.In(0x1F5)),
            new("DRIVE/HEAD 1F6", 6, _controller.In(0x1F6)),
            new("IRQ14", 8, (byte)Irqs, $"{Irqs} zgłoszeń"),
        ];
    }

    private sealed class XtHost : IdeHost
    {
        private readonly XtIdeController _controller = new(CpuHz);

        public XtHost()
        {
            _controller.QueueMedia(Disk);
            _controller.Advance(1);
        }

        public override string Name => "XT-IDE";
        public override byte Status => _controller.In(0x30E);
        public override byte Error => _controller.In(0x308);

        public override void Setup(int cylinder, int head, int sector, int count)
        {
            _controller.Out(0x306, (byte)(0xA0 | head));
            _controller.Out(0x302, (byte)count);
            _controller.Out(0x30A, (byte)sector);
            _controller.Out(0x304, (byte)cylinder);
            _controller.Out(0x30C, (byte)(cylinder >> 8));
        }

        public override void Command(byte command) => _controller.Out(0x30E, command);

        // Dane 8-bitowo: dolny bajt z 300h przesuwa wskaźnik słowa, górny z 301h to zatrzaśnięty bajt tego samego słowa.
        public override ushort ReadWord() => (ushort)(_controller.In(0x300) | _controller.In(0x301) << 8);

        public override void WriteWord(ushort value)
        {
            _controller.Out(0x300, (byte)value);
            _controller.Out(0x301, (byte)(value >> 8));
        }

        public override IReadOnlyList<RegisterView> Registers() =>
        [
            new("STATUS 30E", 7, _controller.In(0x30E)),
            new("ERROR 308", 1, _controller.In(0x308)),
            new("COUNT 302", 2, _controller.In(0x302)),
            new("SECTOR 30A", 3, _controller.In(0x30A)),
            new("CYL LOW 304", 4, _controller.In(0x304)),
            new("CYL HIGH 30C", 5, _controller.In(0x30C)),
            new("DRIVE/HEAD 306", 6, _controller.In(0x306)),
        ];
    }
}
