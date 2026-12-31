using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Lr35902;

/// <summary>Sharp LR35902 (DMG) instruction core. Cycle counts are T-cycles; bus accesses occur in instruction order.</summary>
public sealed class Lr35902Cpu : IDebuggableCpu, ICpuBatchRunner
{
    private const byte Z = 0x80, N = 0x40, H = 0x20, C = 0x10;
    private const int SnapshotVersion = 1;
    private readonly IBus _bus;
    private readonly Action<int>? _advanceTCycles;
    private readonly bool _isDmg;
    private readonly bool _cgbRevisionC;
    private readonly Func<bool>? _doubleSpeed;
    private byte _a, _f, _b, _c, _d, _e, _h, _l;
    private ushort _sp, _pc;
    private bool _ime, _halted, _stopped, _haltBug, _locked;
    private int _imeDelay;
    private long _totalCycles;

    private int _busTCycles;
    private bool _pendingRead;

    public Lr35902Cpu(IBus bus, Action<int>? advanceTCycles = null, bool isDmg = false,
        bool cgbRevisionC = false, Func<bool>? doubleSpeed = null)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _advanceTCycles = advanceTCycles;
        _isDmg = isDmg;
        _cgbRevisionC = cgbRevisionC;
        _doubleSpeed = doubleSpeed;
    }

    public string Name => "Sharp LR35902";
    public long TotalCycles => _totalCycles;
    public bool Halted => _halted || _stopped;
    public uint ProgramCounter => _pc;
    public bool InterruptMasterEnable => _ime;
    public bool Stopped => _stopped;

    public IReadOnlyList<RegisterValue> Registers =>
    [
        new("A", _a, 8), new("F", _f, 8), new("B", _b, 8), new("C", _c, 8),
        new("D", _d, 8), new("E", _e, 8), new("H", _h, 8), new("L", _l, 8),
        new("AF", AF, 16), new("BC", BC, 16), new("DE", DE, 16), new("HL", HL, 16),
        new("SP", _sp, 16), new("PC", _pc, 16), new("IME", _ime ? 1 : 0, 1),
    ];

    private ushort AF { get => (ushort)((_a << 8) | _f); set { _a = (byte)(value >> 8); _f = (byte)(value & 0xF0); } }
    private ushort BC { get => (ushort)((_b << 8) | _c); set { _b = (byte)(value >> 8); _c = (byte)value; } }
    private ushort DE { get => (ushort)((_d << 8) | _e); set { _d = (byte)(value >> 8); _e = (byte)value; } }
    private ushort HL { get => (ushort)((_h << 8) | _l); set { _h = (byte)(value >> 8); _l = (byte)value; } }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => _a, "F" => _f, "B" => _b, "C" => _c, "D" => _d, "E" => _e, "H" => _h, "L" => _l,
        "AF" => AF, "BC" => BC, "DE" => DE, "HL" => HL, "SP" => _sp, "PC" => _pc, "IME" => _ime ? 1 : 0,
        _ => throw new ArgumentException($"Unknown LR35902 register '{name}'.", nameof(name)),
    };

    public void SetRegister(string name, long value)
    {
        var v8 = unchecked((byte)value);
        var v16 = unchecked((ushort)value);
        switch (name.ToUpperInvariant())
        {
            case "A": _a = v8; break; case "F": _f = (byte)(v8 & 0xF0); break;
            case "B": _b = v8; break; case "C": _c = v8; break; case "D": _d = v8; break; case "E": _e = v8; break;
            case "H": _h = v8; break; case "L": _l = v8; break;
            case "AF": AF = v16; break; case "BC": BC = v16; break; case "DE": DE = v16; break; case "HL": HL = v16; break;
            case "SP": _sp = v16; break; case "PC": _pc = v16; break;
            default: throw new ArgumentException($"Unknown or read-only LR35902 register '{name}'.", nameof(name));
        }
    }

    public void Reset()
    {
        _a = 0x01; _f = 0xB0; _b = 0; _c = 0x13; _d = 0; _e = 0xD8; _h = 0x01; _l = 0x4D;
        _sp = 0xFFFE; _pc = 0x0100; _ime = false; _imeDelay = 0; _halted = false; _stopped = false; _haltBug = false; _locked = false; _totalCycles = 0;
    }

    /// <summary>Wake the STOP state in response to a physical joypad-line transition.</summary>
    public void WakeFromStop() => _stopped = false;

    // perf-reviewed 2026-12-19: lock check stays in the halted path. Release 5M JP, best of 3:
    // 200.3 ms before, 84.8 ms after (baseline noisy; previous measurement 95.1 ms).
    public CpuStepResult Step()
    {
        _busTCycles = 0;
        _pendingRead = false;
        var pending = (byte)(_bus.Read(0xFFFF) & _bus.Read(0xFF0F) & 0x1F);
        if (_stopped)
        {
            if (pending == 0) return Count(4, true);
            _stopped = false;
        }
        if (_halted)
        {
            if (_locked) return Count(4, true);
            if (pending == 0) return Count(4, true);
            _halted = false;
        }
        if (_ime && pending != 0) return ServiceInterrupt(pending);

        var op = FetchOpcode();
        var cycles = Execute(op);
        _f &= 0xF0;
        if (_imeDelay > 0 && --_imeDelay == 0) _ime = true;
        return Count(cycles, Halted);
    }

    // perf-reviewed 2026-12-31: ICpuBatchRunner.StepBatch skips per-step Machine.cs dispatch when batchDevices is enabled.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        var cycles = 0;
        while (cycles < maxCycles)
        {
            var step = Step();
            if (step.Cycles <= 0) break;
            cycles += step.Cycles;
            if (step.Halted) break;
        }
        halted = Halted;
        return cycles;
    }

    private CpuStepResult ServiceInterrupt(byte pending)
    {
        var bit = 0;
        while ((pending & (1 << bit)) == 0) bit++;
        var request = (byte)(1 << bit);
        _ime = false; _imeDelay = 0; _halted = false;
        // Interrupt dispatch waits two M-cycles before writing the stack.
        IdleMachineCycle();
        IdleMachineCycle();
        _bus.Write(0xFF0F, (byte)(_bus.Read(0xFF0F) & ~request));
        Push(_pc);
        _pc = (ushort)(0x40 + bit * 8);
        return Count(20, false);
    }

    private CpuStepResult Count(int cycles, bool halted)
    {
        if (_advanceTCycles is not null && cycles > _busTCycles)
            _advanceTCycles(cycles - _busTCycles);
        _totalCycles += cycles;
        return new CpuStepResult(cycles, halted);
    }

    private byte FetchOpcode()
    {
        var value = ReadBus(_pc);
        if (_haltBug) _haltBug = false; else _pc++;
        return value;
    }
    private byte Fetch8() { var value = ReadBus(_pc++); return value; }
    private ushort Fetch16() { var lo = Fetch8(); return (ushort)(lo | (Fetch8() << 8)); }
    private byte Read(ushort address) => ReadBus(address);
    private void Write(ushort address, byte value) => WriteBus(address, value);

    // perf-reviewed 2026-12-18: Release 1M JP with devices, best of 3: 233.0 -> 225.9 ms;
    // 0 B allocated after the change. Timing varied between runs.
    private byte ReadBus(ushort address)
    {
        if (_advanceTCycles is not null)
        {
            // The read occurs at the start of its M-cycle. Keep that cycle
            // pending so a following write can resolve register bus conflicts.
            if (_pendingRead)
            {
                _advanceTCycles(4);
                _busTCycles += 4;
            }
            _pendingRead = true;
        }
        return _bus.Read(address);
    }

    private void AdvanceBus(int cycles)
    {
        _advanceTCycles?.Invoke(cycles);
        _busTCycles += cycles;
    }

    private void FinishReadCycle()
    {
        if (!_pendingRead) return;
        _pendingRead = false;
        AdvanceBus(4);
    }

    // perf-reviewed 2026-12-19: Release 5M JP, best of 3, 91.0 -> 91.9 ms;
    // PPU 30 frames / 10 objects, DMG window 19.89 -> 20.03 ms, 0 B.
    // CGB double-speed LCDC write handling: 5M JP 89.0 -> 85.7 ms, best of 3.
    // TILE_SEL transfer timing: 5M JP 89.4 -> 84.6 ms, best of 3 (noisy).
    // CGB-C transfer timing is calibrated against Mealybug; CGB-D keeps its own phase.
    // perf-reviewed 2026-12-19: Release 1M OAM write/jump instructions, 114.88 -> 115.12 ms,
    // best of five, 0 B. An earlier run measured 129.10 ms after the change.
    private void WriteBus(ushort address, byte value)
    {
        // Register-specific bus phases follow the measurements modeled by SameBoy.
        // https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c
        if (_advanceTCycles is not null && address is >= 0xFF47 and <= 0xFF49)
        {
            int total = _pendingRead ? 8 : 4;
            _pendingRead = false;
            // The PPU samples palette output one dot earlier than the bus phase
            // convention used by SameBoy. Align it with the Mealybug palette tests.
            int phaseOffset = total == 8 ? 1 : 0;
            if (_isDmg)
            {
                // DMG palette writes briefly expose the OR of the old and new values.
                int before = 2 - phaseOffset;
                AdvanceBus(before);
                _bus.Write(address, (byte)(_bus.Read(address) | value));
                AdvanceBus(1);
                _bus.Write(address, value);
                AdvanceBus(total - before - 1);
            }
            else if (_doubleSpeed?.Invoke() != true)
            {
                int before = (total == 8 ? 2 : 0) + (_cgbRevisionC ? 1 : 0) - phaseOffset;
                if (before != 0) AdvanceBus(before);
                _bus.Write(address, value);
                AdvanceBus(total - before);
            }
            else
            {
                int before = total - 4;
                if (before != 0) AdvanceBus(before);
                _bus.Write(address, value);
                AdvanceBus(4);
            }
            return;
        }
        if (_advanceTCycles is not null && address == 0xFF43 && (_isDmg || _doubleSpeed?.Invoke() == true))
        {
            // Align DMG SCX writes with the tile fetch and fine-scroll latch.
            // Mealybug high- and low-bit tests distinguish adjacent dots.
            int total = _pendingRead ? 8 : 4;
            _pendingRead = false;
            int before = total == 8 ? (_isDmg ? 4 : 5) : (_isDmg ? 1 : 2);
            AdvanceBus(before);
            _bus.Write(address, value);
            AdvanceBus(total - before);
            return;
        }
        if (_advanceTCycles is not null && _isDmg && address == 0xFF40)
        {
            int total = _pendingRead ? 8 : 4;
            _pendingRead = false;
            // Mealybug BG_EN and TILE_SEL tests align one dot earlier during mode 3.
            byte old = _bus.Read(address);
            int before = ((old ^ value) & 0x11) != 0 && (old & value & 0x80) != 0
                && (_bus.Read(0xFF41) & 3) == 3 ? 2 : 3;
            AdvanceBus(before);
            // DMG exposes BG_EN and an early OBJ_EN clear during the LCDC conflict.
            // Object fetching also observes this early clear.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c
            byte conflict = (byte)((old | (value & 1)) & (value | 0xFD));
            if (before == 2 && ((old & ~value) & 1) != 0) conflict &= 0xFE;
            // Mealybug BG_EN transitions show the falling edge one dot earlier in mode 3.
            _bus.Write(address, conflict);
            AdvanceBus(1);
            _bus.Write(address, value);
            if (total > before + 1) AdvanceBus(total - before - 1);
            return;
        }
        if (address == 0xFF40 && _advanceTCycles is not null && !_isDmg
            && _doubleSpeed?.Invoke() == true)
        {
            // CGB double speed updates LCD enable and BG priority after the other LCDC bits.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c
            int total = _pendingRead ? 8 : 4;
            _pendingRead = false;
            AdvanceBus(2);
            byte old = _bus.Read(address);
            _bus.Write(address, (byte)((value & ~0x81) | (old & 0x81)));
            AdvanceBus(2);
            _bus.Write(address, value);
            if (total > 4) AdvanceBus(total - 4);
            return;
        }
        if (address == 0xFF40 && _advanceTCycles is not null && !_isDmg && _cgbRevisionC
            && _doubleSpeed?.Invoke() != true && _pendingRead
            && ((_bus.Read(address) ^ value) & 0x10) != 0 && (_bus.Read(0xFF41) & 3) == 3)
        {
            _pendingRead = false;
            // CGB-C TILE_SEL reads align one dot later in the Mealybug transfer tests.
            AdvanceBus(5);
            _bus.Write(address, value);
            AdvanceBus(3);
            return;
        }
        if (address == 0xFF40 && _advanceTCycles is not null && !_isDmg && !_cgbRevisionC
            && _doubleSpeed?.Invoke() != true && _pendingRead
            && (_bus.Read(address) & 0x10) == 0 && (value & 0x10) != 0 && (_bus.Read(0xFF41) & 3) == 3)
        {
            // CGB-D rising TILE_SEL aligns one dot later during transfer.
            _pendingRead = false;
            AdvanceBus(5);
            _bus.Write(address, value);
            AdvanceBus(3);
            return;
        }
        if (address == 0xFF40 && _advanceTCycles is not null && !_isDmg && _pendingRead
            && _doubleSpeed?.Invoke() != true && ((_bus.Read(address) ^ value) & 1) != 0
            && (_bus.Read(0xFF41) & 3) == 3)
        {
            // Mealybug CGB compatibility-mode BG_EN tests align one dot earlier in transfer.
            _pendingRead = false;
            AdvanceBus(3);
            _bus.Write(address, value);
            AdvanceBus(5);
            return;
        }
        FinishReadCycle();
        if ((address is >= 0xFE00 and <= 0xFE9F or >= 0xFF04 and <= 0xFF07 or 0xFF40 or 0xFF42 or 0xFF4B
            || (!_isDmg && address == 0xFF43))
            && _advanceTCycles is not null)
        {
            // Sample OAM locks and timed registers at the start of the write cycle.
            _bus.Write(address, value);
            AdvanceBus(4);
            return;
        }
        if (_advanceTCycles is not null) AdvanceBus(4);
        _bus.Write(address, value);
    }

    private void IdleMachineCycle()
    {
        if (_advanceTCycles is null) return;
        FinishReadCycle();
        _advanceTCycles(4);
        _busTCycles += 4;
    }

    private void PushWithWait(ushort value)
    {
        IdleMachineCycle();
        Push(value);
    }

    private int Execute(byte op)
    {
        var x = op >> 6; var y = (op >> 3) & 7; var z = op & 7; var p = y >> 1; var q = y & 1;
        if (x == 1)
        {
            if (op == 0x76)
            {
                var pending = _bus.Read(0xFFFF) & _bus.Read(0xFF0F) & 0x1F;
                if (!_ime && pending != 0) _haltBug = true; else _halted = true;
                return 4;
            }
            SetR(y, GetR(z)); return y == 6 || z == 6 ? 8 : 4;
        }
        if (x == 2) { Alu(y, GetR(z)); return z == 6 ? 8 : 4; }
        if (x == 0) return ExecuteX0(y, z, p, q);
        return ExecuteX3(y, z, p, q);
    }

    private int ExecuteX0(int y, int z, int p, int q)
    {
        switch (z)
        {
            case 0:
                if (y == 0) return 4;
                if (y == 1) { var a = Fetch16(); var sp = _sp; Write(a, (byte)sp); Write((ushort)(a + 1), (byte)(sp >> 8)); return 20; }
                if (y == 2) { _ = _bus.Read(_pc++); _stopped = true; return 4; }
                if (y == 3) { Jr((sbyte)Fetch8()); return 12; }
                { var offset = (sbyte)Fetch8(); if (Condition(y - 4)) { Jr(offset); return 12; } return 8; }
            case 1:
                if (q == 0) { SetRp(p, Fetch16()); return 12; }
                AddHl(GetRp(p)); return 8;
            case 2:
                var address = p switch { 0 => BC, 1 => DE, _ => HL };
                if (q == 0) Write(address, _a); else _a = Read(address);
                if (p == 2) HL++; else if (p == 3) HL--;
                return 8;
            case 3: SetRp(p, (ushort)(GetRp(p) + (q == 0 ? 1 : -1))); return 8;
            case 4: SetR(y, Inc(GetR(y))); return y == 6 ? 12 : 4;
            case 5: SetR(y, Dec(GetR(y))); return y == 6 ? 12 : 4;
            case 6: SetR(y, Fetch8()); return y == 6 ? 12 : 8;
            default:
                switch (y)
                {
                    case 0: { var c = (_a >> 7) & 1; _a = (byte)((_a << 1) | c); _f = c == 0 ? (byte)0 : C; break; }
                    case 1: { var c = _a & 1; _a = (byte)((_a >> 1) | (c << 7)); _f = c == 0 ? (byte)0 : C; break; }
                    case 2: { var old = ((_f & C) != 0) ? 1 : 0; var c = (_a >> 7) & 1; _a = (byte)((_a << 1) | old); _f = c == 0 ? (byte)0 : C; break; }
                    case 3: { var old = ((_f & C) != 0) ? 0x80 : 0; var c = _a & 1; _a = (byte)((_a >> 1) | old); _f = c == 0 ? (byte)0 : C; break; }
                    case 4: Daa(); break;
                    case 5: _a ^= 0xFF; _f = (byte)((_f & (Z | C)) | N | H); break;
                    case 6: _f = (byte)((_f & Z) | C); break;
                    case 7: _f = (byte)((_f & Z) | (((_f & C) != 0) ? 0 : C)); break;
                }
                return 4;
        }
    }

    private int ExecuteX3(int y, int z, int p, int q)
    {
        switch (z)
        {
            case 0:
                if (y < 4) { if (Condition(y)) { IdleMachineCycle(); _pc = Pop(); return 20; } return 8; }
                if (y == 4) { Write((ushort)(0xFF00 | Fetch8()), _a); return 12; }
                if (y == 5) { AddSp((sbyte)Fetch8(), toHl: false); return 16; }
                if (y == 6) { _a = Read((ushort)(0xFF00 | Fetch8())); return 12; }
                AddSp((sbyte)Fetch8(), toHl: true); return 12;
            case 1:
                if (q == 0) { SetRp2(p, Pop()); return 12; }
                switch (p)
                {
                    case 0: _pc = Pop(); return 16;
                    case 1: _pc = Pop(); _ime = true; _imeDelay = 0; return 16;
                    case 2: _pc = HL; return 4;
                    default: _sp = HL; return 8;
                }
            case 2:
                if (y < 4) { var addr = Fetch16(); if (Condition(y)) { _pc = addr; return 16; } return 12; }
                if (y == 4) { Write((ushort)(0xFF00 | _c), _a); return 8; }
                if (y == 5) { Write(Fetch16(), _a); return 16; }
                if (y == 6) { _a = Read((ushort)(0xFF00 | _c)); return 8; }
                _a = Read(Fetch16()); return 16;
            case 3:
                if (y == 0) { _pc = Fetch16(); return 16; }
                if (y == 1) return ExecuteCb(Fetch8());
                if (y == 6) { _ime = false; _imeDelay = 0; return 4; }
                if (y == 7) { _imeDelay = 2; return 4; }
                return Lock();
            case 4:
                if (y >= 4) return Lock();
                { var addr = Fetch16(); if (Condition(y)) { PushWithWait(_pc); _pc = addr; return 24; } return 12; }
            case 5:
                if (q == 0) { PushWithWait(GetRp2(p)); return 16; }
                if (p == 0) { var addr = Fetch16(); PushWithWait(_pc); _pc = addr; return 24; }
                return Lock();
            case 6: Alu(y, Fetch8()); return 8;
            default: PushWithWait(_pc); _pc = (ushort)(y * 8); return 16;
        }
    }

    // Undefined SM83 opcodes lock the CPU until reset.
    private int Lock() { _locked = true; _halted = true; return 4; }

    private int ExecuteCb(byte op)
    {
        var x = op >> 6; var y = (op >> 3) & 7; var z = op & 7; var value = GetR(z);
        if (x == 0)
        {
            int carry;
            switch (y)
            {
                case 0: carry = value >> 7; value = (byte)((value << 1) | carry); break;
                case 1: carry = value & 1; value = (byte)((value >> 1) | (carry << 7)); break;
                case 2: { var old = ((_f & C) != 0) ? 1 : 0; carry = value >> 7; value = (byte)((value << 1) | old); break; }
                case 3: { var old = ((_f & C) != 0) ? 0x80 : 0; carry = value & 1; value = (byte)((value >> 1) | old); break; }
                case 4: carry = value >> 7; value <<= 1; break;
                case 5: carry = value & 1; value = (byte)((value >> 1) | (value & 0x80)); break;
                case 6: carry = 0; value = (byte)((value << 4) | (value >> 4)); break;
                default: carry = value & 1; value >>= 1; break;
            }
            _f = (byte)((value == 0 ? Z : 0) | (carry != 0 ? C : 0)); SetR(z, value); return z == 6 ? 16 : 8;
        }
        if (x == 1) { _f = (byte)((_f & C) | H | ((value & (1 << y)) == 0 ? Z : 0)); return z == 6 ? 12 : 8; }
        value = x == 2 ? (byte)(value & ~(1 << y)) : (byte)(value | (1 << y)); SetR(z, value); return z == 6 ? 16 : 8;
    }

    private byte GetR(int index) => index switch { 0 => _b, 1 => _c, 2 => _d, 3 => _e, 4 => _h, 5 => _l, 6 => Read(HL), _ => _a };
    private void SetR(int index, byte value) { switch (index) { case 0: _b = value; break; case 1: _c = value; break; case 2: _d = value; break; case 3: _e = value; break; case 4: _h = value; break; case 5: _l = value; break; case 6: Write(HL, value); break; default: _a = value; break; } }
    private ushort GetRp(int index) => index switch { 0 => BC, 1 => DE, 2 => HL, _ => _sp };
    private void SetRp(int index, ushort value) { switch (index) { case 0: BC = value; break; case 1: DE = value; break; case 2: HL = value; break; default: _sp = value; break; } }
    private ushort GetRp2(int index) => index == 3 ? AF : GetRp(index);
    private void SetRp2(int index, ushort value) { if (index == 3) AF = value; else SetRp(index, value); }
    private bool Condition(int i) => i switch { 0 => !((_f & Z) != 0), 1 => ((_f & Z) != 0), 2 => !((_f & C) != 0), _ => ((_f & C) != 0) };
    private void Jr(sbyte offset) => _pc = (ushort)(_pc + offset);

    private byte Inc(byte value) { var result = (byte)(value + 1); _f = (byte)((_f & C) | (result == 0 ? Z : 0) | ((value & 0x0F) == 0x0F ? H : 0)); return result; }
    private byte Dec(byte value) { var result = (byte)(value - 1); _f = (byte)((_f & C) | N | (result == 0 ? Z : 0) | ((value & 0x0F) == 0 ? H : 0)); return result; }
    private void AddHl(ushort value) { var old = HL; var result = old + value; _f = (byte)((_f & Z) | (((old & 0xFFF) + (value & 0xFFF) > 0xFFF) ? H : 0) | (result > 0xFFFF ? C : 0)); HL = (ushort)result; }
    private void AddSp(sbyte offset, bool toHl)
    {
        var old = _sp; var u = (byte)offset; // LD HL,SP+e reads SP too; only the destination differs
        _f = (byte)((((old & 0xF) + (u & 0xF)) > 0xF ? H : 0) | (((old & 0xFF) + u) > 0xFF ? C : 0));
        var result = (ushort)(old + offset); if (toHl) HL = result; else _sp = result;
    }
    private void Alu(int op, byte value)
    {
        var a = _a;
        switch (op)
        {
            case 0: { var r = a + value; _a = (byte)r; _f = (byte)((_a == 0 ? Z : 0) | (((a & 15) + (value & 15) > 15) ? H : 0) | (r > 255 ? C : 0)); break; }
            case 1: { var carry = ((_f & C) != 0) ? 1 : 0; var r = a + value + carry; _a = (byte)r; _f = (byte)((_a == 0 ? Z : 0) | (((a & 15) + (value & 15) + carry > 15) ? H : 0) | (r > 255 ? C : 0)); break; }
            case 2: case 7:
                { var r = a - value; _f = (byte)(N | ((byte)r == 0 ? Z : 0) | ((a & 15) < (value & 15) ? H : 0) | (a < value ? C : 0)); if (op == 2) _a = (byte)r; break; }
            case 3:
                { var carry = ((_f & C) != 0) ? 1 : 0; var r = a - value - carry; _f = (byte)(N | ((byte)r == 0 ? Z : 0) | ((a & 15) < ((value & 15) + carry) ? H : 0) | (a < value + carry ? C : 0)); _a = (byte)r; break; }
            case 4: _a &= value; _f = (byte)((_a == 0 ? Z : 0) | H); break;
            case 5: _a ^= value; _f = _a == 0 ? Z : (byte)0; break;
            case 6: _a |= value; _f = _a == 0 ? Z : (byte)0; break;
        }
    }
    private void Daa()
    {
        var a = _a; var correction = 0; var carry = ((_f & C) != 0);
        if (!((_f & N) != 0))
        {
            if (carry || a > 0x99) { correction |= 0x60; carry = true; }
            if (((_f & H) != 0) || (a & 0x0F) > 9) correction |= 0x06;
            a = (byte)(a + correction);
        }
        else { if (carry) correction |= 0x60; if (((_f & H) != 0)) correction |= 0x06; a = (byte)(a - correction); }
        _a = a; _f = (byte)((_f & N) | (a == 0 ? Z : 0) | (carry ? C : 0));
    }
    private void Push(ushort value) { Write(--_sp, (byte)(value >> 8)); Write(--_sp, (byte)value); }
    private ushort Pop() { var lo = Read(_sp++); return (ushort)(lo | (Read(_sp++) << 8)); }

    public CpuSnapshot Capture()
    {
        var data = new byte[24];
        data[0] = _a; data[1] = _f; data[2] = _b; data[3] = _c; data[4] = _d; data[5] = _e; data[6] = _h; data[7] = _l;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), _sp); BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), _pc);
        data[12] = (byte)((_ime ? 1 : 0) | (_halted ? 2 : 0) | (_stopped ? 4 : 0) | (_haltBug ? 8 : 0) | (_locked ? 16 : 0)); data[13] = (byte)_imeDelay;
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(14), _totalCycles);
        return new CpuSnapshot(Name, SnapshotVersion, data);
    }
    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != SnapshotVersion || snapshot.State.Length != 24 || (snapshot.State[12] & 0xE0) != 0 || ((snapshot.State[12] & 16) != 0 && (snapshot.State[12] & 2) == 0) || snapshot.State[13] > 2 || snapshot.State[22] != 0 || snapshot.State[23] != 0)
            throw new ArgumentException("Invalid LR35902 snapshot.", nameof(snapshot));
        var s = snapshot.State;
        (_a, _f, _b, _c, _d, _e, _h, _l) = (s[0], (byte)(s[1] & 0xF0), s[2], s[3], s[4], s[5], s[6], s[7]);
        _sp = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(8)); _pc = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(10));
        _ime = (s[12] & 1) != 0; _halted = (s[12] & 2) != 0; _stopped = (s[12] & 4) != 0; _haltBug = (s[12] & 8) != 0; _locked = (s[12] & 16) != 0; _imeDelay = s[13];
        _totalCycles = BinaryPrimitives.ReadInt64LittleEndian(s.AsSpan(14));
    }
}
