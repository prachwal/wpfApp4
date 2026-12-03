using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje zegar RTC, konfigurację AT, pamięć rozszerzoną i IRQ układu MC146818.</summary>
public sealed class Cmos146818Demo : ChipDemo
{
    private const long CmosClockHz = 32_768;
    private Cmos146818 _cmos = new(cpuClockHz: CmosClockHz, installedRamBytes: 2 * 1024 * 1024);
    private int _irqCount;

    public override string Id => "cmos.mc146818";
    public override string Chip => "Motorola MC146818";
    public override string Group => "IBM PC";
    public override string Title => "MC146818 — CMOS i RTC";
    public override string Description => "Pokazuje zegar BCD, typy napędów AT, pamięć rozszerzoną, checksum i przerwania RTC.";
    public override long ClockHz => CmosClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("register", "Rejestr CMOS", DemoParameterKind.Choice, 0x10, 0, 0x3F, Choices:
        [new(0x00, "Sekundy"), new(0x02, "Minuty"), new(0x04, "Godziny"), new(0x0A, "Status A"), new(0x0B, "Status B"), new(0x10, "Napęd A/B"), new(0x12, "Typ HDD"), new(0x17, "RAM ext low")]),
        new("value", "Wartość", DemoParameterKind.Number, 0x22, 0, 255),
        new("write", "Zapisz rejestr", DemoParameterKind.Action, 0),
        new("periodic", "IRQ okresowe 1024 Hz", DemoParameterKind.Toggle, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("config", "Konfiguracja AT i suma kontrolna", "Typy napędów (10h), typ dysku twardego (12h), pamięć rozszerzona (17h/18h) i suma 10h–2Dh zgodna z zapisem.",
            new Dictionary<string, double> { ["register"] = 0x10, ["value"] = 0x22, ["periodic"] = 0 }, ["register", "value", "write"]),
        new("clock", "Zegar BCD", "Sekundy i minuty w BCD; po 32 768 taktach przejście sekundy z 59 na 00 i minuta +1.",
            new Dictionary<string, double> { ["register"] = 0x00, ["value"] = 0x59, ["periodic"] = 0 }, ["register", "value", "write"]),
        new("periodic", "IRQ okresowe 1024 Hz", "Rejestr statusu A/B włącza przerwanie okresowe; po 32 taktach IRQ8 i status C = C0h, potem kasowanie odczytem.",
            new Dictionary<string, double> { ["periodic"] = 1 }, ["periodic"]),
        new("manual", "Ręczny zapis rejestru", "Zapis wybranego rejestru CMOS i odczyt zwrotny; zapis do rejestru konfiguracji nie zmienia zegara.",
            new Dictionary<string, double> { ["register"] = 0x10, ["value"] = 0x22, ["periodic"] = 0 }, ["register", "value", "write"]),
    ];

    protected override void OnReset() { _irqCount = 0; CreateCmos(); }
    protected override void OnStep(long cycles) => _cmos.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "write")
        {
            if (value == 0) return;
            Write(_cmos, (byte)Values["register"], (byte)Values["value"]);
            Record("CMOS", $"R{(byte)Values["register"]:X2} ← {(byte)Values["value"]:X2}");
        }
        else if (key == "periodic") ConfigurePeriodic(value != 0);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "config" => ConfigChecks(cancellationToken),
        "clock" => ClockChecks(cancellationToken),
        "periodic" => PeriodicChecks(cancellationToken),
        "manual" => ManualChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> ConfigChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var at = new Cmos146818(cpuClockHz: CmosClockHz, installedRamBytes: 2 * 1024 * 1024);
        var floppyTypes = Read(at, 0x10);
        var hardDiskType = Read(at, 0x12);
        var extendedRam = Read(at, 0x17) | Read(at, 0x18) << 8;
        yield return DemoCheck.True("Domyślna konfiguracja AT", floppyTypes == 0x22 && hardDiskType == 0x20 && extendedRam == 1024,
            "FDD=22, HDD=20, RAM ext=1024 KiB", $"FDD={floppyTypes:X2}, HDD={hardDiskType:X2}, RAM ext={extendedRam} KiB");

        var checksum = new Cmos146818(cpuClockHz: CmosClockHz);
        Write(checksum, 0x10, 0x23);
        var checksumValue = Read(checksum, 0x2E) << 8 | Read(checksum, 0x2F);
        var expected = Enumerable.Range(0x10, 0x1E).Sum(index => Read(checksum, (byte)index));
        yield return DemoCheck.Equal("Checksum konfiguracji 10h–2Dh", expected, checksumValue);
    }

    private static IEnumerable<DemoCheck> ClockChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clock = new Cmos146818(cpuClockHz: CmosClockHz);
        Write(clock, 0x00, 0x59); Write(clock, 0x02, 0x34);
        clock.Advance(CmosClockHz);
        var rollover = Read(clock, 0x00) == 0x00 && Read(clock, 0x02) == 0x35;
        yield return DemoCheck.True("Zegar BCD: przejście sekundy", rollover, "00 s, 35 min", $"{Read(clock, 0x02):X2}:{Read(clock, 0x00):X2}");
    }

    private static IEnumerable<DemoCheck> PeriodicChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var irqs = 0;
        var periodic = new Cmos146818(() => irqs++, cpuClockHz: CmosClockHz);
        Write(periodic, 0x0A, 0x26); Write(periodic, 0x0B, 0x40); // PIE, dzielnik 1024 Hz
        periodic.Advance(CmosClockHz / 1024);
        var irqStatus = Read(periodic, 0x0C);
        var clearedStatus = Read(periodic, 0x0C);
        yield return DemoCheck.True("IRQ okresowe 1024 Hz i kasowanie statusu", irqs == 1 && irqStatus == 0xC0 && clearedStatus == 0,
            "IRQ=1, C0h, potem 00h", $"IRQ={irqs}, status={irqStatus:X2}/{clearedStatus:X2}");
    }

    private static IEnumerable<DemoCheck> ManualChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var manual = new Cmos146818(cpuClockHz: CmosClockHz);
        Write(manual, 0x10, 0x34);
        var readBack = Read(manual, 0x10);
        yield return DemoCheck.Equal("Ręczny zapis: rejestr 10h odczytany zwrotnie", (byte)0x34, readBack);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("SEC", 0x00, Read(_cmos, 0x00)), new("MIN", 0x02, Read(_cmos, 0x02)),
        new("HOUR", 0x04, Read(_cmos, 0x04)), new("FDD", 0x10, Read(_cmos, 0x10)),
        new("HDD", 0x12, Read(_cmos, 0x12)), new("RAM+", 0x17, Read(_cmos, 0x17), $"{Read(_cmos, 0x17) | Read(_cmos, 0x18) << 8} KiB"),
        new("STATUS C", 0x0C, _cmos.PeekRegister(0x0C))
    ];

    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("IRQ8", _irqCount > 0, LedColor.Amber)];

    private void CreateCmos()
    {
        _cmos = new Cmos146818(() => _irqCount++, cpuClockHz: CmosClockHz, installedRamBytes: 2 * 1024 * 1024);
        ConfigurePeriodic(Values["periodic"] != 0);
    }

    private void ConfigurePeriodic(bool enabled)
    {
        Write(_cmos, 0x0A, 0x26);
        Write(_cmos, 0x0B, enabled ? (byte)0x42 : (byte)0x02);
        if (!enabled) _irqCount = 0;
    }

    private static void Write(Cmos146818 cmos, byte index, byte value) { cmos.Out(0x70, index); cmos.Out(0x71, value); }
    private static byte Read(Cmos146818 cmos, byte index) { cmos.Out(0x70, index); return cmos.In(0x71); }
}
