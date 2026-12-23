using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>Register/memory/fetch helpers and ModR/M decoding.</summary>
public sealed partial class Cpu8086
{
    // --- shared register/memory/fetch helpers ---

    private byte GetReg8(int r) => r switch
    {
        0 => _state.AL,
        1 => _state.CL,
        2 => _state.DL,
        3 => _state.BL,
        4 => _state.AH,
        5 => _state.CH,
        6 => _state.DH,
        7 => _state.BH,
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    private void SetReg8(int r, byte v)
    {
        switch (r)
        {
            case 0: _state.AL = v; break;
            case 1: _state.CL = v; break;
            case 2: _state.DL = v; break;
            case 3: _state.BL = v; break;
            case 4: _state.AH = v; break;
            case 5: _state.CH = v; break;
            case 6: _state.DH = v; break;
            case 7: _state.BH = v; break;
            default: throw new ArgumentOutOfRangeException(nameof(r));
        }
    }

    internal ushort GetReg16(int r) => r switch
    {
        0 => _state.AX,
        1 => _state.CX,
        2 => _state.DX,
        3 => _state.BX,
        4 => _state.SP,
        5 => _state.BP,
        6 => _state.SI,
        7 => _state.DI,
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    internal void SetReg16(int r, ushort v)
    {
        switch (r)
        {
            case 0: _state.AX = v; break;
            case 1: _state.CX = v; break;
            case 2: _state.DX = v; break;
            case 3: _state.BX = v; break;
            case 4: _state.SP = v; break;
            case 5: _state.BP = v; break;
            case 6: _state.SI = v; break;
            case 7: _state.DI = v; break;
            default: throw new ArgumentOutOfRangeException(nameof(r));
        }
    }

    /// <summary>Segment-register field is 3 bits wide but only 2 are meaningful — real hardware
    /// ignores bit 2, aliasing values 4-7 to 0-3. Masking with &amp;3 implements that alias for
    /// free rather than as a special case. See docs/emulation/archive/tasks/E24-cpu-8086.md.</summary>
    private ushort GetSegReg(int s) => (s & 3) switch
    {
        0 => _state.ES,
        1 => _state.CS,
        2 => _state.SS,
        3 => _state.DS,
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    private void SetSegReg(int s, ushort v)
    {
        switch (s & 3)
        {
            case 0: _state.ES = v; break;
            case 1: _state.CS = v; break;
            case 2: _state.SS = v; break;
            case 3: _state.DS = v; break;
        }
    }

    /// <summary>Physical address = (segment&lt;&lt;4 + offset), masked to 20 bits — real 8086
    /// silicon only has 20 address pins, so any carry out of bit 19 is dropped (the "A20"
    /// wraparound quirk). See docs/emulation/archive/tasks/E24-cpu-8086.md.</summary>
    private static int PhysicalAddress(ushort segment, ushort offset) => ((segment << 4) + offset) & 0xFFFFF;

    private byte ReadMem8(ushort segment, ushort offset, bool countBusCycle = true)
    {
        var addr = PhysicalAddress(segment, offset);
        if (_exactTimingEnabled && countBusCycle)
        {
            ConsumeEuMemoryRequest();
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            return ReadBusByteTransfer((uint)addr);
        }
        return _bus.Read((uint)addr);
    }

    private void WriteMem8(ushort segment, ushort offset, byte value, bool countBusCycle = true, bool deferT4 = false)
    {
        var addr = PhysicalAddress(segment, offset);
        if (_exactTimingEnabled && countBusCycle)
        {
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            WriteBusByteTransfer((uint)addr, value, deferT4);
            return;
        }
        _bus.Write((uint)addr, value);
    }

    /// <summary>8088: słowo to dwa cykle magistrali 8-bitowej (+4 takty zawsze). 8086: +4 tylko dla słowa pod nieparzystym adresem.</summary>
    private int WordTransferPenalty(ushort offset) => _is8088 || (offset & 1) != 0 ? 4 : 0;

    private ushort ReadMem16(ushort segment, ushort offset)
    {
        _extraCyclesThisStep += WordTransferPenalty(offset);
        if (_exactTimingEnabled)
        {
            ConsumeEuMemoryRequest();
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            return ReadBusWordTransfer(segment, offset);
        }
        return (ushort)(ReadMem8(segment, offset, countBusCycle: false) | (ReadMem8(segment, (ushort)(offset + 1), countBusCycle: false) << 8));
    }

    private void WriteMem16(ushort segment, ushort offset, ushort value, bool deferT4 = false)
    {
        _extraCyclesThisStep += WordTransferPenalty(offset);
        if (_exactTimingEnabled)
        {
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            WriteBusWordTransfer(segment, offset, value, deferT4);
            return;
        }
        WriteMem8(segment, offset, (byte)value, countBusCycle: false);
        WriteMem8(segment, (ushort)(offset + 1), (byte)(value >> 8), countBusCycle: false);
    }

    private byte ReadBusByteTransfer(uint address)
    {
        byte value = 0;
        for (var phase = 1; phase <= 4; phase++)
        {
            if (phase == 3) value = _bus.Read(address);
            RecordBusTState(phase <= 2 ? "MEMR" : "PASV", phase, address, phase == 3 ? value : null);
        }
        return value;
    }

    private void WriteBusByteTransfer(uint address, byte value, bool deferT4 = false)
    {
        for (var phase = 1; phase <= (deferT4 ? 3 : 4); phase++)
        {
            if (phase == 3) _bus.Write(address, value);
            RecordBusTState(phase <= 2 ? "MEMW" : "PASV", phase, address, phase == 3 ? value : null);
        }
        if (deferT4)
        {
            _pendingDataBusT4 = true;
            _pendingDataBusAddress = address;
        }
    }

    private ushort ReadBusWordTransfer(ushort segment, ushort offset)
    {
        var address = PhysicalAddress(segment, offset);
        if (_is8088 || (offset & 1) != 0)
        {
            byte low;
            if (_is8088)
            {
                low = ReadBusByteTransfer((uint)address);
            }
            else
            {
                var firstAddress = (uint)PhysicalAddress(segment, (ushort)(offset - 1));
                var traceAddress = (uint)address;
                low = 0;
                for (var phase = 1; phase <= 4; phase++)
                {
                    if (phase == 3)
                    {
                        _ = _bus.Read(firstAddress);
                        low = _bus.Read((uint)address);
                    }
                    RecordBusTState(phase <= 2 ? "MEMR" : "PASV", phase, traceAddress, phase == 3 ? low : null);
                }
            }
            var high = ReadBusByteTransfer((uint)PhysicalAddress(segment, (ushort)(offset + 1)));
            return (ushort)(low | (high << 8));
        }

        byte lowByte = 0;
        byte highByte = 0;
        var alignedAddress = (uint)address;
        for (var phase = 1; phase <= 4; phase++)
        {
            if (phase == 3)
            {
                lowByte = _bus.Read(alignedAddress);
                highByte = _bus.Read((uint)PhysicalAddress(segment, (ushort)(offset + 1)));
            }
            RecordBusTState(phase <= 2 ? "MEMR" : "PASV", phase, alignedAddress, phase == 3 ? lowByte : null);
        }
        return (ushort)(lowByte | (highByte << 8));
    }

    private void WriteBusWordTransfer(ushort segment, ushort offset, ushort value, bool deferFinalT4)
    {
        if (_is8088 || (offset & 1) != 0)
        {
            if (_is8088)
            {
                WriteBusByteTransfer((uint)PhysicalAddress(segment, offset), (byte)value);
            }
            else
            {
                var busAddress = (uint)PhysicalAddress(segment, offset);
                for (var phase = 1; phase <= 4; phase++)
                {
                    if (phase == 3) _bus.Write((uint)PhysicalAddress(segment, offset), (byte)value);
                    RecordBusTState(phase <= 2 ? "MEMW" : "PASV", phase, busAddress, phase == 3 ? (byte)value : null);
                }
            }
            WriteBusByteTransfer((uint)PhysicalAddress(segment, (ushort)(offset + 1)), (byte)(value >> 8), deferFinalT4);
            return;
        }

        var address = (uint)PhysicalAddress(segment, offset);
        for (var phase = 1; phase <= (deferFinalT4 ? 3 : 4); phase++)
        {
            if (phase == 3)
            {
                _bus.Write(address, (byte)value);
                _bus.Write((uint)PhysicalAddress(segment, (ushort)(offset + 1)), (byte)(value >> 8));
            }
            RecordBusTState(phase <= 2 ? "MEMW" : "PASV", phase, address, phase == 3 ? (byte)value : null);
        }
        if (deferFinalT4)
        {
            _pendingDataBusT4 = true;
            _pendingDataBusAddress = address;
        }
    }

    private void StallForPendingDataBusT4()
    {
        if (_exactTimingEnabled && _pendingDataBusT4)
            AdvancePrefetchCycles(1);
    }

    /// <summary>Pobiera bajt strumienia instrukcji z CS:IP.</summary>
    internal byte ReadImm8(bool currentCycleQueuePop = false)
    {
        byte v;
        if (_exactTimingEnabled && _hasPendingOpcode && _pendingOpcodeAddress == _state.IP)
        {
            v = _pendingOpcode;
            _hasPendingOpcode = false;
        }
        else
        {
            _hasPendingOpcode = false;
            v = _exactTimingEnabled ? ReadInstructionByte(currentCycleQueuePop) : ReadMem8(_state.CS, _state.IP);
        }
        _state.IP++;
        return v;
    }

    internal byte ReadModRm8()
    {
        AdvancePrefetchCycles(1);
        var value = ReadImm8();
        _lastModRmByteTState = _stepTraceTState;
        return value;
    }

    internal byte ReadImmediate8()
    {
        AdvancePrefetchCycles(1);
        var value = ReadImm8(currentCycleQueuePop: true);
        AdvancePrefetchCycles(1);
        return value;
    }

    internal ushort ReadImmediate16()
    {
        AdvancePrefetchCycles(1);
        var low = ReadImm8(currentCycleQueuePop: true);
        AdvancePrefetchCycles(1);
        var high = ReadImm8(currentCycleQueuePop: true);
        AdvancePrefetchCycles(1);
        return (ushort)((high << 8) | low);
    }

    // perf-reviewed 2026-12-22: PC 3M-cycle Release loop, exact 57.53 -> 60.37 ms, fast 46.22 -> 44.94 ms, 0 B (best of five).
    private byte ReadInstructionByte(bool currentCycleQueuePop)
    {
        if (_prefetchCount != 0)
        {
            var head = _prefetchHead;
            if (_prefetchSegments[head] == _state.CS && _prefetchOffsets[head] == _state.IP)
            {
                var value = _prefetchBytes[head];
                _prefetchHead = (head + 1) % PrefetchCapacity;
                _prefetchCount--;
                OnPrefetchQueuePop(currentCycleQueuePop);
                return value;
            }
            ClearPrefetchQueue();
        }

        if (_prefetchTransferPhase != 0)
        {
            var remainingTransferCycles = 4 - _prefetchTransferPhase;
            _extraCyclesThisStep += remainingTransferCycles;
            AdvancePrefetchCycles(remainingTransferCycles);
            if (_prefetchCount != 0 && _prefetchSegments[_prefetchHead] == _state.CS &&
                _prefetchOffsets[_prefetchHead] == _state.IP)
            {
                var value = _prefetchBytes[_prefetchHead];
                _prefetchHead = (_prefetchHead + 1) % PrefetchCapacity;
                _prefetchCount--;
                return value;
            }
        }

        // A fetch can already be in the BIU's address-preparation pipeline.
        // Finish it instead of issuing a second fetch for the same byte.
        if (_busPreparationOwner == BusOwner.Prefetch && _busPreparationSegment == _state.CS &&
            _busPreparationOffset == _state.IP)
        {
            while (_prefetchCount == 0)
            {
                _extraCyclesThisStep++;
                AdvancePrefetchCycles(1);
            }
            var value = _prefetchBytes[_prefetchHead];
            _prefetchHead = (_prefetchHead + 1) % PrefetchCapacity;
            _prefetchCount--;
            OnPrefetchQueuePop(currentCycleQueuePop);
            return value;
        }

        var address = PhysicalAddress(_state.CS, _state.IP);
        var busOffset = !_is8088 && (_state.IP & 1) != 0 ? (ushort)(_state.IP - 1) : _state.IP;
        var busAddress = (uint)PhysicalAddress(_state.CS, busOffset);
        // The T2 prefetch decision must use this fetch, including when the EU
        // requested it directly from an empty queue.
        _prefetchTransferSegment = _state.CS;
        _prefetchTransferOffset = _state.IP;
        _prefetchTransferByteCount = !_is8088 && (_state.IP & 1) == 0 ? 2 : 1;
        byte fetched = 0;
        for (var phase = 1; phase <= 4; phase++)
        {
            byte? data = null;
            if (phase == 3)
            {
                if (!_is8088 && (_state.IP & 1) == 0)
                {
                    fetched = _bus.Read((uint)address);
                    var nextOffset = (ushort)(_state.IP + 1);
                    var nextByte = _bus.Read((uint)PhysicalAddress(_state.CS, nextOffset));
                    EnqueuePrefetchByte(_state.CS, nextOffset, nextByte);
                }
                else
                {
                    if (!_is8088) _ = _bus.Read(busAddress);
                    fetched = _bus.Read((uint)address);
                }
                data = fetched;
            }
            RecordBusTState(phase <= 2 ? "CODE" : "PASV", phase, busAddress, data);
        }
        CompletePrefetchTransfer();
        return fetched;
    }

    internal ushort ReadImm16()
    {
        byte lo = ReadImm8();
        byte hi = ReadImm8();
        return (ushort)((hi << 8) | lo);
    }

    internal void Push16(ushort value, bool deferT4 = false)
    {
        _state.SP = (ushort)(_state.SP - 2);
        WriteMem16(_state.SS, _state.SP, value, deferT4);
    }

    // perf-reviewed 2026-12-22: Release PUSH/POP/JMP, 250k steps, median of three best-of-5 runs:
    // fast 30.23→30.48 ms, exact 74.13→71.20 ms, 0 B; 8088 follows the stack bus trace.
    // The stack microcode requests the bus after opcode handoff. PUSH first computes
    // SP-2, while POP requests the read in its first microinstruction.
    private void PushOperand16(ushort value)
    {
        if (!_exactTimingEnabled) { Push16(value); return; }
        _euBusRequestTState = _stepTraceTState + 4;
        ConsumeEuMemoryRequest();
        Push16(value, deferT4: true);
        if (_is8088) _exactStepCyclesFollowTrace = true;
    }

    private ushort PopOperand16()
    {
        if (!_exactTimingEnabled) return Pop16();
        // A preceding deferred write still owns T4 during the next opcode handoff.
        _euBusRequestTState = _stepTraceTState + (_is8088 && !_pendingDataBusT4 ? 1 : 2);
        ushort value = Pop16();
        if (_is8088) _exactStepCyclesFollowTrace = true;
        return value;
    }

    /// <summary>PUSH SP specifically pushes the value AFTER decrementing (its own new value) — the
    /// opposite of 80286+, and not reproducible by the generic Push16(GetReg16(4)) pattern since
    /// that would read SP's OLD value before Push16 decrements it. See
    /// docs/emulation/archive/tasks/E24-cpu-8086.md.</summary>
    private void PushSp()
    {
        _state.SP = (ushort)(_state.SP - 2);
        WriteMem16(_state.SS, _state.SP, _state.SP);
    }

    internal ushort Pop16()
    {
        ushort value = ReadMem16(_state.SS, _state.SP);
        _state.SP = (ushort)(_state.SP + 2);
        return value;
    }

    private static bool EvenParity(byte v) => (BitOperations.PopCount(v) & 1) == 0;

    // --- ModR/M decode ---
    // Operandy ModR/M są dekodowane do osobnego typu, aby zachować prosty interfejs metod.

    internal RmOperand DecodeRm(byte modrm, bool scheduleMemoryRead = false, bool earlyDirectRead = false)
    {
        int mod = (modrm >> 6) & 3;
        int rm = modrm & 7;
        if (mod == 3)
        {
            return new RmOperand(rm);
        }

        ushort offset = ComputeEffectiveAddress(mod, rm, out ushort defaultSegment, scheduleMemoryRead, earlyDirectRead);
        return new RmOperand(_segmentOverride ?? defaultSegment, offset);
    }

    /// <summary>The 16-bit ModR/M effective-address table — see docs/emulation/archive/tasks/E24-cpu-8086.md
    /// for the full table this implements, including the mod=00,r/m=110 direct-address exception
    /// (no BP, just a raw disp16) handled as the first branch below.</summary>
    // perf-reviewed 2026-12-22: Release direct ADD/JMP, 250k steps, median of three best-of-5 runs:
    // fast 47.59→47.91 ms, exact 119.50→124.54 ms, 0 B; bus request follows displacement decode.
    private ushort ComputeEffectiveAddress(int mod, int rm, out ushort defaultSegment, bool scheduleMemoryRead = false, bool earlyDirectRead = false)
    {
        // EA-calculation cost table (docs/emulation/archive/tasks/E24-cpu-8086.md) — added here rather than
        // at each ModR/M-decoding call site, since every memory operand passes through exactly
        // once regardless of which instruction is decoding it. Segment-prefix cost is charged
        // when its byte is decoded, so implicit-memory instructions receive it too.
        if (mod == 0 && rm == 6)
        {
            defaultSegment = _state.DS;
            AdvancePrefetchCycles(2);
            var low = ReadImm8();
            AdvancePrefetchCycles(1);
            var high = ReadImm8();
            // GRP2's direct read starts during EAFINISH; other reads request it afterwards.
            if (scheduleMemoryRead) _euBusRequestTState = _stepTraceTState + (earlyDirectRead ? 0 : 2);
            _extraCyclesThisStep += 6; // displacement only
            AdvancePrefetchCycles(4);
            return (ushort)((high << 8) | low);
        }

        ushort baseSum;
        int eaCost;
        switch (rm)
        {
            case 0: baseSum = (ushort)(_state.BX + _state.SI); defaultSegment = _state.DS; eaCost = 7; break; // BX+SI
            case 1: baseSum = (ushort)(_state.BX + _state.DI); defaultSegment = _state.DS; eaCost = 8; break; // BX+DI
            case 2: baseSum = (ushort)(_state.BP + _state.SI); defaultSegment = _state.SS; eaCost = 8; break; // BP+DI's sibling: BP+SI uses the "8" bucket
            case 3: baseSum = (ushort)(_state.BP + _state.DI); defaultSegment = _state.SS; eaCost = 7; break; // BP+DI uses the "7" bucket
            case 4: baseSum = _state.SI; defaultSegment = _state.DS; eaCost = 5; break;
            case 5: baseSum = _state.DI; defaultSegment = _state.DS; eaCost = 5; break;
            case 6: baseSum = _state.BP; defaultSegment = _state.SS; eaCost = 5; break; // mod != 0 here
            default: baseSum = _state.BX; defaultSegment = _state.DS; eaCost = 5; break; // case 7
        }

        var baseEaCost = eaCost;
        // +4 whichever addressing shape it is: "Base or Index alone" (5) -> "Displacement +
        // Base/Index" (9); "Base+Index" (7/8) -> "Base+Index+Displacement" (11/12) — see
        // E24 implementation report's EA table, every row is exactly +4 apart once a
        // displacement byte/word is added.
        if (mod == 1)
        {
            AdvancePrefetchCycles(baseEaCost - 1);
            baseSum = (ushort)(baseSum + (sbyte)ReadImm8());
            eaCost += 4;
            if (scheduleMemoryRead) ScheduleEuMemoryAccess(eaCost);
            AdvancePrefetchCycles(6);
        }
        else if (mod == 2)
        {
            AdvancePrefetchCycles(baseEaCost - 2);
            var low = ReadImm8(currentCycleQueuePop: true);
            AdvancePrefetchCycles(1);
            var high = ReadImm8(currentCycleQueuePop: true);
            baseSum = (ushort)(baseSum + (short)((high << 8) | low));
            eaCost += 4;
            if (scheduleMemoryRead) ScheduleEuMemoryAccess(eaCost);
            AdvancePrefetchCycles(6);
        }
        else
        {
            if (scheduleMemoryRead) ScheduleEuMemoryAccess(eaCost);
            AdvancePrefetchCycles(eaCost + 1);
        }
        _extraCyclesThisStep += eaCost;
        return baseSum;
    }

    internal byte ReadRm8(RmOperand op) => op.IsMemory ? ReadMem8(op.Segment, op.Offset) : GetReg8(op.Register);

    internal void WriteRm8(RmOperand op, byte v, bool deferT4 = false)
    {
        if (op.IsMemory) WriteMem8(op.Segment, op.Offset, v, deferT4: deferT4);
        else SetReg8(op.Register, v);
    }

    internal ushort ReadRm16(RmOperand op) => op.IsMemory ? ReadMem16(op.Segment, op.Offset) : GetReg16(op.Register);

    internal void WriteRm16(RmOperand op, ushort v, bool deferT4 = false)
    {
        if (op.IsMemory) WriteMem16(op.Segment, op.Offset, v, deferT4: deferT4);
        else SetReg16(op.Register, v);
    }
}
