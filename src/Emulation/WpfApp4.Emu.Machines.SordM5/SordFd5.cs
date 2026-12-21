using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordFd5State(byte[] Ram, CpuSnapshot Cpu, Ppi8255State Ppi,
    Fdc765State Fdc, byte Data, byte Control, long Credit, long MotorRemaining, bool Nmi, long ClockRemainder,
    bool Ready = false);

// FD-5 has its own Z80, 16 KB ROM, RAM, 8255 host interface and µPD765.
// Port mapping: https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp
// The 74LS138 decodes A4–A7; only the FDC also uses A0.
// https://dlabi.cz/data/imgs/schemata/PCB-schema-FD-5-A2-Zeravsky.png
public sealed class SordFd5 : IBus, IPortBus
{
    private readonly byte[] _rom = new byte[0x4000];
    private readonly byte[] _ram = new byte[0x1000];
    public SordPi5 Interface { get; }
    internal void Disconnect() => Interface.Nmi -= _cpu.RaiseNmi;
    private readonly CpuZ80 _cpu;
    private long _credit, _motorRemaining, _clockRemainder;
    private bool _ready;

    public SordFd5(ReadOnlySpan<byte> rom, SordPi5? parallelInterface = null)
    {
        if (rom.Length != _rom.Length) throw new ArgumentException("FD-5 requires a 16 KB ROM.", nameof(rom));
        rom.CopyTo(_rom);
        Fdc = new Fdc765(1, 4_000_000);
        _cpu = new CpuZ80(this, this);
        Interface = parallelInterface ?? new();
        Interface.Nmi += _cpu.RaiseNmi;
        Reset();
    }

    public Fdc765 Fdc { get; }
    public void Reset()
    {
        Array.Clear(_ram);
        Interface.Reset();
        _cpu.Reset();
        Fdc.Reset();
        _credit = _motorRemaining = _clockRemainder = 0;
        _ready = false;
    }

    // Two 6116 chips use A0–A10 and separate selects from A14–A15.
    // perf-reviewed 2026-12-20: Release, 12M RAM writes/reads and ROM reads,
    // 27.29 -> 33.38 ms, 0 B per access. Extra decoding models the two 6116 chips.
    public byte Read(uint address)
    {
        ushort a = (ushort)address;
        return a < 0x4000 ? _rom[a] : a < 0x8000 ? (byte)0xff : _ram[(a & 0x7ff) | ((a & 0x4000) >> 3)];
    }

    public void Write(uint address, byte value)
    {
        ushort a = (ushort)address;
        if (a >= 0x8000) _ram[(a & 0x7ff) | ((a & 0x4000) >> 3)] = value;
    }

    // perf-reviewed 2026-12-20: Release, 12M accesses, read 96.29 -> 100.55 ms,
    // write 42.72 -> 39.29 ms; 0 B per access. A4–A7 decoding follows the board.
    public byte In(ushort port) => (port & 0xF0) switch
    {
        0 => (port & 1) == 0 ? Fdc.ReadStatus() : Fdc.ReadData(),
        0x10 => ReadHostData(),
        0x30 => Interface.PeripheralReadStatus(),
        _ => 0xFF
    };

    private byte ReadHostData() => Interface.PeripheralReadData();

    public void Out(ushort port, byte value)
    {
        switch (port & 0xF0)
        {
            case 0: if ((port & 1) != 0) Fdc.WriteData(value); break;
            case 0x10: Interface.PeripheralWriteData(value); break;
            case 0x20: Interface.PeripheralWriteControl(value); break;
            case 0x40:
                _motorRemaining = 3L * SordM5Bus.ClockHz;
                Fdc.SetMotor(true);
                PollReady();
                break;
            case 0x50: Fdc.TerminalCount(); break;
        }
    }

    public byte HostRead(ushort port) => Interface.HostRead(port);
    public void HostWrite(ushort port, byte value) => Interface.HostWrite(port, value);

    public void Advance(long cycles)
    {
        PollReady();
        long scaled = cycles * 4_000_000 + _clockRemainder;
        _credit += scaled / SordM5Bus.ClockHz;
        _clockRemainder = scaled % SordM5Bus.ClockHz;
        while (_credit > 0)
        {
            _cpu.SetIrq(Fdc.InterruptRequest);
            int step = _cpu.Step().Cycles;
            if (step <= 0) break;
            _credit -= step;
            Fdc.Advance(step);
        }
        if (_motorRemaining > 0 && (_motorRemaining -= cycles) <= 0)
        {
            Fdc.SetMotor(false);
            PollReady();
        }
    }

    private void PollReady()
    {
        // READY comes from the drive connector through 74LS14. Model a mounted,
        // spinning drive as ready; the 8272 reports changes through SIS.
        bool ready = Fdc.IsPioDriveReady(0);
        if (ready == _ready) return;
        _ready = ready;
        Fdc.SignalReadyChange(0, ready);
    }

    public SordFd5State CaptureState()
    {
        var pi = Interface.CaptureState();
        return new((byte[])_ram.Clone(), _cpu.Capture(), pi.Ppi,
            Fdc.CaptureState(), pi.Data, pi.Control, _credit, _motorRemaining, pi.Nmi, _clockRemainder, _ready);
    }

    public void RestoreState(SordFd5State state)
    {
        if (state.Ram.Length == 0xC000)
        {
            // Older states stored the entire 4000–FFFF range.
            Array.Copy(state.Ram, 0x4000, _ram, 0, 0x800);
            Array.Copy(state.Ram, 0x8000, _ram, 0x800, 0x800);
        }
        else state.Ram.CopyTo(_ram, 0);
        _cpu.Restore(state.Cpu);
        Interface.RestoreState(new(state.Ppi, state.Data, state.Control, state.Nmi));
        Fdc.RestoreState(state.Fdc);
        _credit = state.Credit;
        _motorRemaining = state.MotorRemaining;
        _clockRemainder = state.ClockRemainder;
        Fdc.SetMotor(_motorRemaining > 0);
        _ready = state.Ready;
    }
}
