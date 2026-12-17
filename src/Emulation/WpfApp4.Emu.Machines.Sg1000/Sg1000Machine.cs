using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Sg1000;

public sealed record Sg1000Snapshot(
    CpuSnapshot Cpu,
    Sg1000BusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Sn76489Snapshot Psg,
    long FrameNumber);

public sealed class Sg1000Machine : IMachineFrameDisplay
{
    private long _frameNumber;

    public Sg1000Machine(string profile = "sg1000")
    {
        Bus = new Sg1000Bus(profile);
        Cpu = new CpuZ80(Bus, Bus);
        Sg1000CpuCore core = new(Cpu, Bus);
        Bus.AttachCpu(core);
        Machine = new Machine(core, Bus, [Bus], new MachineTiming(Sg1000Bus.ClockHz), continueWhenHalted: true);
        Machine.Reset();
    }

    public static Sg1000Machine Create(string profile = "sg1000", byte[]? cartridgeRom = null)
    {
        Sg1000Machine machine = new(profile);
        if (cartridgeRom is not null)
        {
            machine.Bus.LoadCartridge(cartridgeRom);
            machine.Reset();
        }

        return machine;
    }

    public string Name => Bus.Profile == "sc3000" ? "Sega SC-3000" : "Sega SG-1000";
    public Machine Machine { get; }
    public Sg1000Bus Bus { get; }
    public CpuZ80 Cpu { get; }
    public long FrameNumber => _frameNumber;
    public long TotalCycles => Machine.TotalCpuCycles;

    public (int Width, int Height) FrameSize => Bus.FrameSize;
    public long FrameVersion => Bus.FrameVersion;
    public int Columns => Bus.Columns;
    public int Rows => Bus.Rows;
    public ReadOnlySpan<byte> TextCells => Bus.TextCells;

    public void Reset()
    {
        Machine.Reset();
        _frameNumber = 0;
    }

    public void StepFrame()
    {
        _ = Machine.Run(Sg1000Bus.CyclesPerFrame, CancellationToken.None);
        _frameNumber++;
    }

    public long CopyFrameTo(Span<uint> argb) => Bus.CopyFrameTo(argb);

    public string DisassembleAt(ushort address, int instructionCount = 1) =>
        DisassemblerZ80.Disassemble(addr => Bus.Read(addr), address, instructionCount);

    public Sg1000Snapshot Capture() =>
        new(Machine.Cpu.Capture(), Bus.CaptureState(), Bus.Vdp.CaptureState(), Bus.Psg.Capture(), _frameNumber);

    public void Restore(Sg1000Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.Vdp.RestoreState(snapshot.Vdp);
        Bus.Psg.Restore(snapshot.Psg);
        Bus.RestoreState(snapshot.Bus);
        Machine.Cpu.Restore(snapshot.Cpu);
        _frameNumber = snapshot.FrameNumber;
    }

    public byte[] CaptureSnapshot()
    {
        using MemoryStream ms = new();
        using BinaryWriter writer = new(ms);
        writer.Write(_frameNumber);
        byte[] ram = Bus.CaptureRam();
        writer.Write(ram.Length);
        writer.Write(ram);
        return ms.ToArray();
    }

    public void RestoreSnapshot(byte[] data)
    {
        using MemoryStream ms = new(data);
        using BinaryReader reader = new(ms);
        _frameNumber = reader.ReadInt64();
        int len = reader.ReadInt32();
        byte[] ram = reader.ReadBytes(len);
        Bus.RestoreRam(ram);
    }

    private sealed class Sg1000CpuCore(CpuZ80 cpu, Sg1000Bus bus) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset() => cpu.Reset();

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest())
            {
                bus.Reset();
                Reset();
            }

            return cpu.Step();
        }

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
