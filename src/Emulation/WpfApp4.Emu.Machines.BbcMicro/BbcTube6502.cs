using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcTube6502State(byte[] Ram, byte[] Rom, bool RomIn, bool ResetHeld,
    bool LastNmi, long CycleBalance, CpuSnapshot Cpu, BbcTubeState Ula);

// b-em 6502tube.c maps the 2 KiB bootstrap repeatedly at F000–FFFF until R1 status is read.
public sealed class BbcTube6502 : IBus
{
    private readonly byte[] _ram = new byte[65536];
    private readonly byte[] _rom;
    private bool _romIn, _resetHeld, _lastNmi;
    private long _cycleBalance;

    public BbcTube6502(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 2048) throw new ArgumentException("Tube ROM must be 2048 bytes.", nameof(rom));
        _rom = (byte[])rom.Clone();
        Ula = new BbcTubeUla();
        _romIn = true;
        Cpu = new Cpu6502(this);
    }

    public BbcTubeUla Ula { get; }
    public Cpu6502 Cpu { get; }

    public byte Read(uint address)
    {
        address &= 0xffff;
        if (address is >= 0xfef8 and <= 0xfeff)
        {
            if (address == 0xfef8) _romIn = false;
            return Ula.ParasiteRead((int)address);
        }
        return _romIn && address >= 0xf000 ? _rom[address & 0x7ff] : _ram[address];
    }

    public void Write(uint address, byte value)
    {
        address &= 0xffff;
        if (address is >= 0xfef8 and <= 0xfeff) Ula.ParasiteWrite((int)address, value);
        else _ram[address] = value;
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Ula.Reset();
        _romIn = true;
        _resetHeld = _lastNmi = false;
        _cycleBalance = 0;
        Cpu.Reset();
    }

    public void Advance(long hostCycles)
    {
        // 3 MHz parasite against the 2 MHz host; retain instruction overshoot as debt.
        bool held = Ula.ParasiteReset;
        if (_resetHeld && !held)
        {
            _romIn = true;
            Cpu.Reset();
        }
        _resetHeld = held;
        if (held) { _cycleBalance = 0; _lastNmi = false; return; }
        _cycleBalance += hostCycles * 3;
        while (_cycleBalance > 0)
        {
            Cpu.SetIrq(Ula.ParasiteIrq);
            bool nmi = Ula.ParasiteNmi;
            if (nmi && !_lastNmi) Cpu.RaiseNmi();
            _lastNmi = nmi;
            int cycles = Cpu.Step().Cycles;
            _cycleBalance -= Math.Max(1, cycles) * 2L;
        }
    }

    public BbcTube6502State Capture() => new((byte[])_ram.Clone(), (byte[])_rom.Clone(), _romIn,
        _resetHeld, _lastNmi, _cycleBalance, Cpu.Capture(), Ula.Capture());

    public void Restore(BbcTube6502State state)
    {
        if (state.Ram.Length != _ram.Length || state.Rom.Length != _rom.Length)
            throw new InvalidDataException("Invalid Tube 6502 state.");
        state.Ram.CopyTo(_ram, 0);
        state.Rom.CopyTo(_rom, 0);
        _romIn = state.RomIn; _resetHeld = state.ResetHeld; _lastNmi = state.LastNmi;
        _cycleBalance = state.CycleBalance;
        Ula.Restore(state.Ula);
        Cpu.Restore(state.Cpu);
    }
}
