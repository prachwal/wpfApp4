using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime;
using Cdp1802Cpu = WpfApp4.Emu.Cpu.Cdp1802.Cpu;
using SharedSnapshot = WpfApp4.Emu.Abstractions.CpuSnapshot;

namespace WpfApp4.Emu.Machines.CosmacVip;

public sealed record CosmacVipSnapshot(
    SharedSnapshot Cpu,
    CosmacVipBusSnapshot Bus,
    Cdp1861PixieSnapshot Pixie);

/// <summary>
/// COSMAC VIP machine orchestration.
/// </summary>
public sealed class CosmacVipMachine
{
    public const string ProfileName = "cosmacvip";
    public const int DefaultClockHz = 1_750_000; // 1.75 MHz standard VIP clock
    public const int CyclesPerFrame = DefaultClockHz / 60;

    private readonly LinePins _pins;

    private CosmacVipMachine(
        Machine machine,
        CosmacVipBus bus,
        Cdp1861Pixie pixie,
        CosmacVipKeypadAndSound keypad,
        LinePins pins)
    {
        Machine = machine;
        Bus = bus;
        Pixie = pixie;
        Keypad = keypad;
        _pins = pins;
    }

    public Machine Machine { get; }
    public CosmacVipBus Bus { get; }
    public Cdp1861Pixie Pixie { get; }
    public CosmacVipKeypadAndSound Keypad { get; }

    public static CosmacVipMachine Create(int clockHz = DefaultClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        CosmacVipBus bus = new();
        Cdp1861Pixie pixie = new();
        CosmacVipKeypadAndSound keypad = new();
        LinePins pins = new();
        VipIoAdapter io = new(bus, pixie, keypad, pins);

        Cdp1802Cpu cpu = new(bus, pins: pins, io: io, dma: io, qOutput: io);
        Machine machine = new(cpu, bus, [pixie, keypad], new MachineTiming(clockHz), continueWhenHalted: true);
        machine.Reset();
        // The CDP1802 initialization cycle forces X = P = R0 = 0; complete it before programs set R0.
        _ = machine.RunInstruction();

        return new CosmacVipMachine(machine, bus, pixie, keypad, pins);
    }

    public void Reset()
    {
        Machine.Reset();
        Bus.Reset();
        SyncPins();
        _ = Machine.RunInstruction();
    }

    public void LoadProgram(ushort loadAddress, ReadOnlySpan<byte> program, ushort? startAddress = null)
    {
        if (program.IsEmpty)
        {
            throw new ArgumentException("Program cannot be empty.", nameof(program));
        }

        if (loadAddress >= CosmacVipBus.RamSize || program.Length > CosmacVipBus.RamSize - loadAddress)
        {
            throw new ArgumentOutOfRangeException(nameof(loadAddress), "Program must fit in COSMAC VIP RAM.");
        }

        if (loadAddress < CosmacVipBus.RomSize || startAddress is < CosmacVipBus.RomSize)
        {
            Bus.SetRomAtZero(false);
        }

        Bus.WriteBlock(loadAddress, program);
        if (Machine.Cpu is IDebuggableCpu debuggable)
        {
            debuggable.SetRegister("R0", startAddress ?? loadAddress);
        }
    }

    public byte Peek(ushort address) => Bus.Read(address);

    public string DisassembleAt(ushort address, int instructionCount = 1) =>
        DisassemblerCdp1802.Disassemble(addr => Bus.Read(addr), address, instructionCount);

    public void StepFrame()
    {
        SyncPins();
        _ = Machine.Run(CyclesPerFrame, CancellationToken.None);
        SyncPins();
    }

    public long CopyFrameTo(Span<uint> bgra) => Pixie.CopyFrameTo(bgra);

    public CosmacVipSnapshot Capture() =>
        new(Machine.Cpu.Capture(), Bus.CaptureState(), Pixie.CaptureState());

    public void Restore(CosmacVipSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.RestoreState(snapshot.Bus);
        Pixie.RestoreState(snapshot.Pixie);
        Machine.Cpu.Restore(snapshot.Cpu);
        SyncPins();
    }

    public void SyncPins()
    {
        _pins.Ef1 = Pixie.Ef1Active;
        _pins.Ef3 = !Keypad.Ef3State;
    }

    private sealed class VipIoAdapter(
        CosmacVipBus bus,
        Cdp1861Pixie pixie,
        CosmacVipKeypadAndSound keypad,
        LinePins pins) : IPortBus, IDmaBus, IQOutput
    {
        public byte In(ushort port)
        {
            byte value = port switch
            {
                1 => pixie.Read(port),
                2 => keypad.Read(port),
                _ => 0xFF
            };
            pins.Ef1 = pixie.Ef1Active;
            pins.Ef3 = !keypad.Ef3State;
            return value;
        }

        public void Out(ushort port, byte value)
        {
            switch (port)
            {
                case 1:
                    pixie.Write(port, value);
                    break;
                case 2:
                    keypad.Write(port, value);
                    break;
                case 4:
                    bus.SetRomAtZero(false);
                    break;
            }

            pins.Ef1 = pixie.Ef1Active;
            pins.Ef3 = !keypad.Ef3State;
        }

        public byte ReadInput() => 0xFF;

        public void WriteOutput(byte value)
        {
        }

        public void OnQChanged(bool value)
        {
        }
    }
}
