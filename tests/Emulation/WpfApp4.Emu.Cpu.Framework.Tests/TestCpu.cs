using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Framework.Tests;

public sealed record TestConfig(int Count = 256) : CpuConfig("Test CPU", Count);

/// <summary>Minimalny CPU testowy: 00 NOP, 3C INC A, 76 HLT (po 4 cykle), 0F ADD A,10 (5 cykli + 2 dodatkowe).</summary>
public class TestCpu : CpuBase<TestCpu, TestConfig>
{
    public TestCpu(IBus bus) : base(new TestConfig(), bus) { }

    protected TestCpu(IBus bus, TestConfig config) : base(config, bus) { }

    public byte A { get; set; }

    public int ResetCalls { get; private set; }

    public byte SeenOpcode { get; private set; }

    /// <summary>Ile razy baza zapytała o obsługę przerwania.</summary>
    public int InterruptChecks { get; private set; }

    /// <summary>Gdy true, <see cref="TryServiceInterrupt"/> obsługuje przerwanie: zdejmuje IRQ/NMI, skacze pod 0x100, 7 cykli.</summary>
    public bool ServiceInterrupts { get; set; }

    protected override bool TryServiceInterrupt(out int cycles)
    {
        InterruptChecks++;
        if (!ServiceInterrupts)
        {
            cycles = 0;
            return false;
        }

        IrqAsserted = false;
        NmiPending = false;
        Halted = false;
        ProgramCounter = 0x100;
        cycles = 7;
        return true;
    }

    public override IReadOnlyList<RegisterValue> Registers => [new("A", A, 8), new("PC", ProgramCounter, 16)];

    public override long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => A,
        "PC" => ProgramCounter,
        _ => throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name)),
    };

    public override void SetRegister(string name, long value)
    {
        switch (name.ToUpperInvariant())
        {
            case "A": A = (byte)value; break;
            case "PC": ProgramCounter = (ushort)value; break;
            default: throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name));
        }
    }

    protected override unsafe void Configure(OpcodeTable<TestCpu> table)
    {
        table.Set(0x00, &Nop, 4);
        table.Set(0x3C, &IncA, 4);
        table.Set(0x76, &Hlt, 4);
        table.Set(0x0F, &AddTen, 5);
        table.Set(0x01, &RecordOpcode, 4);
        table.Set(0x02, &RecordOpcode, 4);
    }

    /// <summary>Wywołuje <see cref="Configure"/> na tabeli już zapieczętowanej (ścieżka błędu).</summary>
    public void ConfigureAgain() => Configure(Table);

    private static int Nop(TestCpu cpu) => 0;

    private static int RecordOpcode(TestCpu cpu)
    {
        cpu.SeenOpcode = cpu.CurrentOpcode;
        return 0;
    }

    private static int IncA(TestCpu cpu)
    {
        cpu.A++;
        return 0;
    }

    private static int Hlt(TestCpu cpu)
    {
        cpu.Halted = true;
        return 0;
    }

    private static int AddTen(TestCpu cpu)
    {
        cpu.A += 10;
        return 2;
    }

    protected override void OnReset()
    {
        ResetCalls++;
        A = 0;
    }

    protected override byte[] CaptureExtra() => [A];

    protected override void RestoreExtra(byte[] data) => A = data[0];
}
