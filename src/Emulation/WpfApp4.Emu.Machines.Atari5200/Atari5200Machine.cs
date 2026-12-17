using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Atari5200;

public static class Atari5200Machine
{
    public const string ProfileName = "atari-5200";

    public static BuiltMachine Create(byte[]? biosRom = null, byte[]? cartridgeRom = null)
    {
        var bus = new Atari5200Bus(biosRom);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        var cpu = new Cpu6502(new Atari5200CpuBus(bus));
        var core = new Atari5200CpuCore(cpu, bus);
        var machine = new Machine(core, bus, [bus], new MachineTiming(bus.ClockHz));
        machine.Reset();
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["antic"] = bus.Antic,
            ["gtia"] = bus.Gtia,
            ["pokey"] = bus.Pokey,
        };
        return new BuiltMachine(machine, devices);
    }

    private sealed class Atari5200CpuBus(Atari5200Bus bus) : IBus
    {
        public byte Read(uint address) => bus.ReadCpu(address);
        public void Write(uint address, byte value) => bus.Write(address, value);
    }

    private sealed class Atari5200CpuCore(Cpu6502 cpu, Atari5200Bus bus) : IDebuggableCpu, IInterruptible, ICpuInstructionSlice
    {
        private bool _nmi;

        public string Name => "MOS 6502 (Atari 5200)";
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted && !bus.ResetPending;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;
        public bool IsInstructionSliceContinuation => !cpu.InstructionBoundary;

        public void Reset()
        {
            _nmi = false;
            cpu.Reset();
        }

        public CpuStepResult Step()
        {
            var cycles = 0;
            do
            {
                TickCpu();
                bus.Advance(1);
                cycles++;
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuStepResult StepSlice() => TickCpu();

        private CpuStepResult TickCpu()
        {
            if ((cpu.InstructionBoundary || cpu.Halted) && bus.TakeResetRequest())
            {
                bus.Reset();
                Reset();
            }

            cpu.SetIrq(bus.IrqAsserted);
            var nmi = bus.NmiAsserted;
            if (nmi && !_nmi) cpu.RaiseNmi();
            _nmi = nmi;
            cpu.Rdy = !bus.Antic.CpuStolenThisCycle;
            cpu.Tick();
            return new CpuStepResult(1, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (snapshot.CpuName != Name)
            {
                throw new ArgumentException("Snapshot does not match Atari 5200 core.", nameof(snapshot));
            }

            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
