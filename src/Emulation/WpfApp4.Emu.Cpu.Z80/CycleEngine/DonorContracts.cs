// Adapted from E:\emulators\vibe-emulator-002\src\Z80. The donor's internal bus
// contracts stay local to the cycle engine; CpuZ80 bridges them to application APIs.

namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

public interface ICpuCore
{
    int Pending { get; }
    bool Jammed { get; }
    long Cycles { get; }
    ushort InstructionPc { get; }
    byte Opcode { get; }
    void Reset(ushort pc = 0);
    void Tick();
    void Stall();
}

public interface ICpuCore<TState> : ICpuCore where TState : struct
{
    ref TState State { get; }
}

public interface IInterruptLines
{
    bool IrqLevel { get; set; }
    bool NmiLevel { get; set; }
}

public interface IMemoryBus
{
    byte Read(ushort address);
    void Write(ushort address, byte value);
}

public interface IPortBus
{
    byte Input(ushort port);
    void Output(ushort port, byte value);
}