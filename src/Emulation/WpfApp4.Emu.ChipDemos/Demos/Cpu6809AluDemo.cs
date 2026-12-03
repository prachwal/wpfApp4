using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M6809;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Wykonuje krótki program MC6809 sprawdzający dodawanie 16-bitowe i zapis D do pamięci.</summary>
public sealed class Cpu6809AluDemo : ChipDemo
{
    private DemoBus _bus = CreateBus();
    private Cpu6809 _cpu;

    // Strona czyta rejestry (Snapshot) zanim jakikolwiek Reset wystartuje; CPU musi istnieć od razu, inaczej NullReferenceException.
    public Cpu6809AluDemo() => _cpu = new Cpu6809(_bus);

    public override string Id => "cpu.6809.alu";
    public override string Chip => "Motorola 6809";
    public override string Group => "Commodore SuperPET";
    public override string Title => "6809 — ALU 16-bit";
    public override string Description => "Uruchamia LDD, ADDD i STD: wynik $1235 trafia do pamięci przez magistralę.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("alu16", "LDD / ADDD / STD — 16 bitów", "Program ładuje D, dodaje 1 (ADDD) i zapisuje wynik pod $1000 w porządku big-endian.", null, []),
    ];

    protected override void OnReset()
    {
        _bus = CreateBus();
        _cpu = new Cpu6809(_bus);
        Record("RESET", $"PC={_cpu.ProgramCounter:X4}");
    }

    protected override void OnStep(long cycles)
    {
        var remaining = cycles;
        while (remaining > 0)
        {
            var result = _cpu.Step();
            remaining -= result.Cycles;
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var bus = CreateBus();
        var cpu = new Cpu6809(bus);
        var first = cpu.Step();
        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.True("LDD ładuje rejestr D", first.Cycles == 3 && cpu.GetRegister("D") == 0x1234,
            "D=1234h", $"D={cpu.GetRegister("D"):X4}, cykle={first.Cycles}");

        cpu.Step();
        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.Equal("ADDD dodaje liczbę 16-bitową", 0x1235L, cpu.GetRegister("D"));

        cpu.Step();
        yield return DemoCheck.True("STD zapisuje wynik w big-endian", bus.Read(0x1000) == 0x12 && bus.Read(0x1001) == 0x35,
            "12 35 pod adresem 1000h", $"{bus.Read(0x1000):X2} {bus.Read(0x1001):X2}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
        [.. _cpu.Registers.Select((register, index) => new RegisterView(register.Name, index, (byte)register.Value, register.Value.ToString("X", CultureInfo.InvariantCulture)))];

    protected override string? ReadText() => $"D={_cpu.GetRegister("D"):X4}, [1000]={_bus.Read(0x1000):X2} {_bus.Read(0x1001):X2}";

    private static DemoBus CreateBus()
    {
        var bus = new DemoBus();
        byte[] program = [0xCC, 0x12, 0x34, 0xC3, 0x00, 0x01, 0xFD, 0x10, 0x00, 0x20, 0xFE];
        program.CopyTo(bus.Memory, 0x8000);
        bus.Memory[0xFFFE] = 0x80;
        bus.Memory[0xFFFF] = 0x00;
        return bus;
    }

    private sealed class DemoBus : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(uint address) => Memory[(ushort)address];
        public void Write(uint address, byte value) => Memory[(ushort)address] = value;
    }
}
