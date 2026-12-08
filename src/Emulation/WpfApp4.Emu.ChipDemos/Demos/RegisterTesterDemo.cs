using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.ChipDemos.Tools;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Uniwersalny tester rejestrów układów z katalogu.</summary>
public sealed class RegisterTesterDemo : ChipDemo
{
    private readonly ChipCatalogEntry _entry;
    private IDevice _device;
    private ChipBus _bus;
    private RegisterInfo _selected;
    private byte _lastRead;
    private string? _text;
    public RegisterTesterDemo(ChipCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
        _device = entry.Create();
        _bus = entry.Bus(_device);
        _selected = entry.Registers[0];
    }
    public override string Id => $"regs.{_entry.Id}";
    public override string Chip => _entry.Name;
    public override string Group => "Narzędzia — rejestry";
    public override string Title => $"Rejestry: {_entry.Name}";
    public override string Description => $"Pozwala bezpiecznie odczytywać i zapisywać rejestry układu {_entry.Name}. Tryb automatyczny sprawdza rejestry oznaczone jako bezpieczne oraz odporność układu na reset i taktowanie.";
    public override long ClockHz => _entry.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("register", "Rejestr", DemoParameterKind.Choice, _entry.Registers[0].Offset, 0, Math.Max(0, _entry.Registers.Max(static item => item.Offset)), 1, Choices: _entry.Registers.Select(static item => new DemoChoice(item.Offset, $"{item.Offset:X2} — {item.Name}")).ToArray()),
        new("value", "Wartość", DemoParameterKind.Number, 0, 0, 255, 1),
        new("write", "Zapisz", DemoParameterKind.Action, 0),
        new("read", "Odczytaj", DemoParameterKind.Action, 0)
    ];
    protected override void OnReset()
    {
        _device = _entry.Create();
        _device.Reset();
        PrepareGenericDevice(_device);
        _bus = _entry.Bus(_device);
        _selected = _entry.Registers[0];
        _lastRead = 0;
        _text = null;
    }
    protected override void OnStep(long cycles) => _device.Advance(cycles);
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("test", "Test bezpiecznych rejestrów", "Zapis i odczyt rejestrów oznaczonych jako bezpieczne, na świeżym układzie.", null, []),
        new("reset", "Reset i taktowanie", "Układ resetuje się i przyjmuje 10 000 taktów bez wyjątku.", null, []),
        new("manual", "Ręczny odczyt i zapis", "Wybierz rejestr, wpisz wartość i użyj Zapisz lub Odczytaj; sprawdzeń automatycznych brak.", null, ["register", "value", "write", "read"]),
    ];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "test" => RegisterChecks(cancellationToken),
        "reset" => ResetChecks(),
        "manual" => [],
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private IEnumerable<DemoCheck> RegisterChecks(CancellationToken cancellationToken)
    {
        foreach (var check in RegisterTester.Run(CreateFreshBus, _entry.Registers)) { cancellationToken.ThrowIfCancellationRequested(); yield return check; }
    }

    private IEnumerable<DemoCheck> ResetChecks()
    {
        var resetWorks = true;
        var advanceWorks = true;
        try { var device = _entry.Create(); device.Reset(); }
        catch (Exception) { resetWorks = false; }
        try { var device = _entry.Create(); device.Reset(); device.Advance(10_000); }
        catch (Exception) { advanceWorks = false; }
        yield return DemoCheck.True("Reset układu", resetWorks, "Reset bez wyjątku", resetWorks ? "Reset bez wyjątku" : "Wyjątek podczas resetu");
        yield return DemoCheck.True("Taktowanie układu", advanceWorks, "Advance(10000) bez wyjątku", advanceWorks ? "Advance(10000) bez wyjątku" : "Wyjątek podczas taktowania");
    }
    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "register") _selected = _entry.Registers.First(item => item.Offset == (int)value);
        else if (key == "write" && value != 0)
        {
            var written = (byte)Values["value"];
            _bus.Write(_selected.Offset, written);
            _text = $"Zapis {written:X2} do {_selected.Name}";
            Record("BUS", _text);
        }
        else if (key == "read" && value != 0)
        {
            _lastRead = _bus.Read(_selected.Offset);
            _text = $"{_selected.Name} = {_lastRead:X2}";
            Record("BUS", _text);
        }
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new(_selected.Name, _selected.Offset, _lastRead, _selected.Decode?.Invoke(_lastRead))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => _entry.Irq is null ? [] : [new("IRQ", _entry.Irq(_device), LedColor.Red)];
    protected override string? ReadText() => _text;

    private ChipBus CreateFreshBus()
    {
        var device = _entry.Create();
        device.Reset();
        PrepareGenericDevice(device);
        return _entry.Bus(device);
    }

    private void PrepareGenericDevice(IDevice device)
    {
        if (_entry.Id == "ppi8255") ((WpfApp4.Emu.Abstractions.Chips.Ppi8255)device).Out(3, 0x80);
    }
}
