using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Console68000;

/// <summary>Minimal 68000 console system. ROM reset vectors are copied into RAM before every CPU reset.</summary>
public sealed class Console68000Machine
{
    private Console68000Machine(Machine machine, Console68000Bus bus, Console68000Console console) { Machine = machine; Bus = bus; Console = console; }
    public Machine Machine { get; }
    public Console68000Bus Bus { get; }
    public Console68000Console Console { get; }
    public const int RamLength = Console68000Bus.RamSize;

    public static Console68000Machine Create(Action<byte> output, int clockHz = 4_000_000)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        Console68000Console console = new();
        console.OutputByte += output;
        Console68000Bus bus = new(Console68000Firmware.BuildRom(), console.WriteOutput);
        console.Attach(bus);
        // The MC68000 reads SSP and PC from addresses 0 and 4. The specified ROM lives at F00000,
        // so mirror only the two reset vectors into RAM; PC then enters ROM at F00008.
        Array.Copy(Console68000Firmware.BuildRom(), 0, bus.DirectRam, 0, 8);
        Cpu68000 cpu = new(bus);
        bus.AttachCpu(cpu);
        Machine machine = new(cpu, bus, [bus], new MachineTiming(clockHz), continueWhenHalted: true);
        return new Console68000Machine(machine, bus, console);
    }

    public static Console68000Machine Create(int clockHz = 4_000_000) => Create(_ => { }, clockHz);

    public byte Peek(uint address) => address is Console68000Bus.InputAddress or Console68000Bus.StatusAddress ? (byte)0 : Bus.Read(address);

    public Console68000MachineSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.DirectRam.ToArray(), Bus.Capture());

    public void Restore(Console68000MachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is not { Length: RamLength }) throw new ArgumentException("Invalid console RAM snapshot.", nameof(snapshot));
        Machine.Cpu.Restore(snapshot.Cpu);
        snapshot.Ram.CopyTo(Bus.DirectRam, 0);
        Bus.Restore(snapshot.Bus);
    }

    public void LoadProgram(uint loadAddress, ReadOnlySpan<byte> program, uint? startAddress = null)
    {
        LoadBinary(program, loadAddress);
        if (startAddress is { } pc) ((WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)Machine.Cpu).SetRegister("PC", pc);
        else ((WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)Machine.Cpu).SetRegister("PC", loadAddress);
    }

    public void Reset()
    {
        Bus.ResetInput();
        Array.Copy(Console68000Firmware.BuildRom(), 0, Bus.DirectRam, 0, 8);
        Machine.Reset();
    }

    public void LoadBinary(ReadOnlySpan<byte> data, uint loadAddress = 0x1000)
    {
        if (data.IsEmpty) throw new ArgumentException("Binary is empty.", nameof(data));
        if (loadAddress < 8 || loadAddress >= Console68000Bus.RamSize || data.Length > Console68000Bus.RamSize - loadAddress)
            throw new ArgumentOutOfRangeException(nameof(loadAddress), "Binary must fit in RAM from $000008 through $0FFFFF.");
        data.CopyTo(Bus.DirectRam.AsSpan((int)loadAddress));
    }
}
