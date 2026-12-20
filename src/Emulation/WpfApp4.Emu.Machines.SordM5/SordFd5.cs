using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordFd5State(byte[] Ram, CpuSnapshot Cpu, Ppi8255State Ppi,
    Fdc765State Fdc, byte Data, byte Control, long Credit, long MotorRemaining, bool Nmi, long ClockRemainder);

// FD-5 has its own Z80, 16 KB ROM, RAM, 8255 host interface and µPD765.
// Port mapping: https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp
public sealed class SordFd5 : IBus, IPortBus
{
    private readonly byte[] _rom = new byte[0x4000];
    private readonly byte[] _ram = new byte[0xC000];
    private readonly Ppi8255 _ppi = new();
    private readonly CpuZ80 _cpu;
    private byte _data, _control;
    private long _credit, _motorRemaining, _clockRemainder;
    private bool _nmi;

    public SordFd5(ReadOnlySpan<byte> rom)
    {
        if (rom.Length != _rom.Length) throw new ArgumentException("FD-5 requires a 16 KB ROM.", nameof(rom));
        rom.CopyTo(_rom);
        Fdc = new Fdc765(1, 4_000_000);
        _cpu = new CpuZ80(this, this);
        Reset();
    }

    public Fdc765 Fdc { get; }
    public void Reset()
    {
        Array.Clear(_ram);
        _ppi.Reset();
        _cpu.Reset();
        Fdc.Reset();
        _data = _control = 0;
        _credit = _motorRemaining = _clockRemainder = 0;
        _nmi = false;
    }

    public byte Read(uint address)
    {
        ushort a = (ushort)address;
        return a < 0x4000 ? _rom[a] : _ram[a - 0x4000];
    }

    public void Write(uint address, byte value)
    {
        ushort a = (ushort)address;
        if (a >= 0x4000) _ram[a - 0x4000] = value;
    }

    public byte In(ushort port) => (port & 0xFF) switch
    {
        0 => Fdc.ReadStatus(),
        1 => Fdc.ReadData(),
        0x10 => ReadHostData(),
        0x30 => ReadStatus(),
        _ => 0xFF
    };

    private byte ReadHostData()
    {
        _ppi.SetAckA(false);
        _ppi.SetAckA(true);
        return _data;
    }

    private byte ReadStatus()
    {
        byte pc = _ppi.In(2);
        return (byte)(((pc >> 7) & 1) << 3 | ((pc >> 5) & 1) << 2 |
            ((_ppi.PortB & 0x80) >> 6) | (_ppi.PortB & 1));
    }

    public void Out(ushort port, byte value)
    {
        switch (port & 0xFF)
        {
            case 1: Fdc.WriteData(value); break;
            case 0x10:
                _data = value;
                _ppi.PortAInput = value;
                _ppi.SetStrobeA(false);
                _ppi.SetStrobeA(true);
                break;
            case 0x20: _control = value; break;
            case 0x40:
                _motorRemaining = 3L * SordM5Bus.ClockHz;
                Fdc.SetMotor(true);
                break;
            case 0x50: Fdc.TerminalCount(); break;
        }
    }

    public byte HostRead(ushort port)
    {
        int p = port & 3;
        if (p == 0) _ppi.PortAInput = _data;
        if (p == 2)
        {
            _ppi.SetPortCInput(0, (_control & 2) != 0);
            _ppi.SetPortCInput(1, (_control & 4) != 0);
            _ppi.SetPortCInput(2, (_control & 1) != 0);
            _ppi.SetPortCInput(4, (_control & 8) != 0);
            _ppi.SetPortCInput(6, (_control & 16) != 0);
        }
        return _ppi.In((ushort)p);
    }

    public void HostWrite(ushort port, byte value)
    {
        int p = port & 3;
        _ppi.Out((ushort)p, value);
        if (p == 0) _data = value;
        if (p == 1)
        {
            bool nmi = (value & 0x40) == 0;
            if (nmi && !_nmi) _cpu.RaiseNmi();
            _nmi = nmi;
        }
    }

    public void Advance(long cycles)
    {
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
            Fdc.SetMotor(false);
    }

    public SordFd5State CaptureState() => new((byte[])_ram.Clone(), _cpu.Capture(), _ppi.CaptureState(),
        Fdc.CaptureState(), _data, _control, _credit, _motorRemaining, _nmi, _clockRemainder);

    public void RestoreState(SordFd5State state)
    {
        state.Ram.CopyTo(_ram, 0);
        _cpu.Restore(state.Cpu);
        _ppi.RestoreState(state.Ppi);
        Fdc.RestoreState(state.Fdc);
        _data = state.Data;
        _control = state.Control;
        _credit = state.Credit;
        _motorRemaining = state.MotorRemaining;
        _nmi = state.Nmi;
        _clockRemainder = state.ClockRemainder;
        Fdc.SetMotor(_motorRemaining > 0);
    }
}
