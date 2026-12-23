using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Register/memory/fetch helpers and ModR/M decoding.</summary>
public sealed partial class Cpu80286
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
    /// free rather than as a special case. See docs/emulation/archive/tasks/E24-cpu-80286.md.</summary>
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
        int segment = s & 3;
        if (segment == 1)
        {
            RaiseUndefinedOpcode();
            return;
        }
        if (!_state.ProtectedModeEnabled)
        {
            SetSegmentSelector(segment, v, RealModeSegmentCache(segment, v));
            return;
        }
        LoadProtectedDataSegment(segment, v);
    }

    private void SetSegmentSelector(int segment, ushort selector, Cpu80286SegmentCache cache)
    {
        switch (segment)
        {
            case 0: _state.ES = selector; _state.EsCache = cache; break;
            case 1: _state.CS = selector; _state.CsCache = cache; break;
            case 2: _state.SS = selector; _state.SsCache = cache; break;
            case 3: _state.DS = selector; _state.DsCache = cache; break;
        }
    }

    private static Cpu80286SegmentCache RealModeSegmentCache(int segment, ushort selector) =>
        new(selector, (uint)selector << 4, 0xFFFF, (byte)(segment == 1 ? 0x9B : 0x93), true);

    private void LoadProtectedDataSegment(int segment, ushort selector)
    {
        if ((selector & 0xFFFC) == 0 && segment is 0 or 3)
        {
            SetSegmentSelector(segment, selector, default);
            return;
        }
        if (!TryReadDescriptor(selector, out var descriptor, out uint descriptorAddress))
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }

        byte access = descriptor.AccessRights;
        bool code = (access & 0x08) != 0;
        bool conforming = code && (access & 0x04) != 0;
        int dpl = (access >> 5) & 3;
        int rpl = selector & 3;
        bool validType = segment == 2
            ? !code && (access & 0x02) != 0
            : !code || (access & 0x02) != 0;
        if ((access & 0x10) == 0 || !validType || (segment == 2 ? dpl != CurrentPrivilegeLevel || rpl != CurrentPrivilegeLevel :
                conforming ? dpl > CurrentPrivilegeLevel : dpl < CurrentPrivilegeLevel || dpl < rpl))
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }
        if ((access & 0x80) == 0)
        {
            ServiceProtectedFault(segment == 2 ? (byte)12 : (byte)11, SelectorErrorCode(selector));
            return;
        }

        if ((access & 1) == 0)
        {
            access |= 1;
            _bus.Write((descriptorAddress + 5) & 0x00FF_FFFF, access);
            descriptor = descriptor with { AccessRights = access };
        }
        SetSegmentSelector(segment, selector, descriptor);
    }

    /// <summary>Translates a selector and offset through the 80286 hidden segment cache.</summary>
    private int PhysicalAddress(ushort segment, ushort offset, Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified,
        bool write = false, bool execute = false)
    {
        if (!_state.ProtectedModeEnabled)
        {
            if (!_realModeCachesCustom) return (segment << 4) + offset;
            var real = segmentRegister switch
            {
                Cpu80286SegmentRegister.CS => _state.CsCache,
                Cpu80286SegmentRegister.SS => _state.SsCache,
                Cpu80286SegmentRegister.DS => _state.DsCache,
                Cpu80286SegmentRegister.ES => _state.EsCache,
                _ when segment == _state.CS => _state.CsCache,
                _ when segment == _state.SS => _state.SsCache,
                _ when segment == _state.DS => _state.DsCache,
                _ when segment == _state.ES => _state.EsCache,
                _ => default,
            };
            return real.Valid ? (int)((real.Base + offset) & 0x00FF_FFFF) : (segment << 4) + offset;
        }

        Cpu80286SegmentCache cache = segmentRegister switch
        {
            Cpu80286SegmentRegister.CS => _state.CsCache,
            Cpu80286SegmentRegister.SS => _state.SsCache,
            Cpu80286SegmentRegister.DS => _state.DsCache,
            Cpu80286SegmentRegister.ES => _state.EsCache,
            _ when segment == _state.CS => _state.CsCache,
            _ when segment == _state.SS => _state.SsCache,
            _ when segment == _state.DS => _state.DsCache,
            _ when segment == _state.ES => _state.EsCache,
            _ => default,
        };
        if (!cache.Valid)
        {
            ServiceProtectedFault(segmentRegister == Cpu80286SegmentRegister.SS ? (byte)12 : (byte)13, 0);
            return 0;
        }

        byte type = (byte)(cache.AccessRights & 0x0F);
        bool code = (type & 0x08) != 0;
        bool readable = !code || (type & 0x02) != 0;
        bool writable = !code && (type & 0x02) != 0;
        if ((execute && !code) || (!execute && write && !writable) || (!execute && !write && !readable))
        {
            ServiceProtectedFault(segmentRegister == Cpu80286SegmentRegister.SS ? (byte)12 : (byte)13, 0);
            return 0;
        }
        bool expandDown = !code && (type & 0x04) != 0;
        if (expandDown ? offset <= cache.Limit : offset > cache.Limit)
        {
            ServiceProtectedFault(segmentRegister == Cpu80286SegmentRegister.SS ? (byte)12 : (byte)13, 0);
            return 0;
        }
        return (int)((cache.Base + offset) & 0x00FF_FFFF);
    }

    private byte ReadMem8(ushort segment, ushort offset, bool countBusCycle = true,
        Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified, bool execute = false)
    {
        var addr = PhysicalAddress(segment, offset, segmentRegister, execute: execute);
        if (_exactTimingEnabled && countBusCycle)
        {
            ConsumeEuMemoryReadRequest();
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            return ReadBusByteTransfer((uint)addr);
        }
        return _bus.Read((uint)addr);
    }

    private void WriteMem8(ushort segment, ushort offset, byte value, bool countBusCycle = true, bool deferT4 = false,
        Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified)
    {
        var addr = PhysicalAddress(segment, offset, segmentRegister, write: true);
        if (_exactTimingEnabled && countBusCycle)
        {
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            WriteBusByteTransfer((uint)addr, value, deferT4);
            return;
        }
        _bus.Write((uint)addr, value);
    }

    /// <summary>Intel 80286 PRM: nieparzyste słowo wymaga dodatkowego transferu, co kosztuje dwa takty.</summary>
    // perf-reviewed 2026-12-23: Release, 20k exact MOV/JMP, best of 5: bez wait 14,6 -> 13,9 ms,
    // z wait 16,0 -> 15,1 ms; 0 B w obu pomiarach (Cpu80286WaitPerformanceTests).
    private static int WordTransferPenalty(ushort offset) => (offset & 1) != 0 ? 2 : 0;

    /// <summary>A word operand starting at offset FFFF crosses the 64K segment limit. In real mode the
    /// 80286 raises #GP(0); if the access is on the stack (SS) it first restores SS:SP to the values in
    /// effect at the start of the instruction, so the exception frame lands on the pre-instruction stack
    /// (hardware-captured LEAVE/ENTER vectors). Protected mode keeps the #SS/#GP distinction.</summary>
    private void ServiceWordLimitFault(Cpu80286SegmentRegister segmentRegister)
    {
        if (!_state.ProtectedModeEnabled)
        {
            // The 80286 falls back to the pre-instruction SS:SP only when the current stack cannot
            // hold the 6-byte exception frame (e.g. LEAVE with SP=FFFF). A fault on a memory operand
            // whose effective address happens to be SS:FFFF while SP itself is usable pushes the
            // frame on the already-updated stack instead (POP word [BP+SI] vectors).
            if (segmentRegister == Cpu80286SegmentRegister.SS && _state.SP > 0xFFFA)
            {
                _state.SS = _instructionStartSs;
                _state.SP = _instructionStartSp;
            }
            ServiceFault(13);
            return;
        }
        ServiceProtectedFault(segmentRegister == Cpu80286SegmentRegister.SS ? (byte)12 : (byte)13, 0);
    }

    private ushort ReadMem16(ushort segment, ushort offset,
        Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified)
    {
        if (offset == ushort.MaxValue)
        {
            ServiceWordLimitFault(segmentRegister);
            return 0xFFFF;
        }
        _extraCyclesThisStep += WordTransferPenalty(offset);
        if (_exactTimingEnabled)
        {
            _ = PhysicalAddress(segment, offset, segmentRegister);
            _ = PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister);
            ConsumeEuMemoryReadRequest();
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            return ReadBusWordTransfer(segment, offset, segmentRegister);
        }
        if (!_state.ProtectedModeEnabled && !_realModeCachesCustom)
        {
            // Tryb rzeczywisty bez dokładnego taktowania: adres liczymy raz (ten sam wynik co PhysicalAddress dla offset+1).
            // Po LOADALL (bufory segmentów poza selektor<<4) idziemy ogólną ścieżką przez bufory.
            var address = (uint)(segment << 4) + offset;
            return (ushort)(_bus.Read(address) | (_bus.Read(address + 1) << 8));
        }
        _ = PhysicalAddress(segment, offset, segmentRegister);
        _ = PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister);
        return (ushort)(ReadMem8(segment, offset, countBusCycle: false, segmentRegister) |
            (ReadMem8(segment, (ushort)(offset + 1), countBusCycle: false, segmentRegister) << 8));
    }

    private void WriteMem16(ushort segment, ushort offset, ushort value, bool deferT4 = false,
        Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified)
    {
        if (offset == ushort.MaxValue)
        {
            ServiceWordLimitFault(segmentRegister);
            return;
        }
        _ = PhysicalAddress(segment, offset, segmentRegister, write: true);
        _ = PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister, write: true);
        _extraCyclesThisStep += WordTransferPenalty(offset);
        if (_exactTimingEnabled)
        {
            StallForPendingDataBusT4();
            StallForPrefetchTransfer();
            WriteBusWordTransfer(segment, offset, value, deferT4, segmentRegister);
            return;
        }
        WriteMem8(segment, offset, (byte)value, countBusCycle: false, segmentRegister: segmentRegister);
        WriteMem8(segment, (ushort)(offset + 1), (byte)(value >> 8), countBusCycle: false, segmentRegister: segmentRegister);
    }

    private byte ReadBusByteTransfer(uint address)
    {
        byte value = 0;
        for (var phase = 1; phase <= 4; phase++)
        {
            if (phase == 3) value = _bus.Read(address);
            RecordMemoryBusTState(phase <= 2 ? "MEMR" : "PASV", phase, address, phase == 3 ? value : null);
        }
        return value;
    }

    private void WriteBusByteTransfer(uint address, byte value, bool deferT4 = false)
    {
        for (var phase = 1; phase <= (deferT4 ? 3 : 4); phase++)
        {
            if (phase == 3) _bus.Write(address, value);
            RecordMemoryBusTState(phase <= 2 ? "MEMW" : "PASV", phase, address, phase == 3 ? value : null);
        }
        if (deferT4)
        {
            _pendingDataBusT4 = true;
            _pendingDataBusAddress = address;
        }
    }

    private ushort ReadBusWordTransfer(ushort segment, ushort offset, Cpu80286SegmentRegister segmentRegister)
    {
        var address = PhysicalAddress(segment, offset, segmentRegister);
        if ((offset & 1) != 0)
        {
            byte low;
            var firstAddress = (uint)PhysicalAddress(segment, (ushort)(offset - 1), segmentRegister);
            var traceAddress = (uint)address;
            low = 0;
            for (var phase = 1; phase <= 4; phase++)
            {
                if (phase == 3)
                {
                    _ = _bus.Read(firstAddress);
                    low = _bus.Read((uint)address);
                }
                RecordMemoryBusTState(phase <= 2 ? "MEMR" : "PASV", phase, traceAddress, phase == 3 ? low : null);
            }
            var high = ReadBusByteTransfer((uint)PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister));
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
                highByte = _bus.Read((uint)PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister));
            }
            RecordMemoryBusTState(phase <= 2 ? "MEMR" : "PASV", phase, alignedAddress, phase == 3 ? lowByte : null);
        }
        return (ushort)(lowByte | (highByte << 8));
    }

    private void WriteBusWordTransfer(ushort segment, ushort offset, ushort value, bool deferFinalT4, Cpu80286SegmentRegister segmentRegister)
    {
        if ((offset & 1) != 0)
        {
            var busAddress = (uint)PhysicalAddress(segment, offset, segmentRegister, write: true);
            for (var phase = 1; phase <= 4; phase++)
            {
                if (phase == 3) _bus.Write((uint)PhysicalAddress(segment, offset, segmentRegister, write: true), (byte)value);
                RecordMemoryBusTState(phase <= 2 ? "MEMW" : "PASV", phase, busAddress, phase == 3 ? (byte)value : null);
            }
            WriteBusByteTransfer((uint)PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister, write: true), (byte)(value >> 8), deferFinalT4);
            return;
        }

        var address = (uint)PhysicalAddress(segment, offset, segmentRegister, write: true);
        for (var phase = 1; phase <= (deferFinalT4 ? 3 : 4); phase++)
        {
            if (phase == 3)
            {
                _bus.Write(address, (byte)value);
                _bus.Write((uint)PhysicalAddress(segment, (ushort)(offset + 1), segmentRegister, write: true), (byte)(value >> 8));
            }
            RecordMemoryBusTState(phase <= 2 ? "MEMW" : "PASV", phase, address, phase == 3 ? (byte)value : null);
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
        if (_instructionByteCount == 10)
            ServiceFault(13, 0); // 80286 raises #GP when an instruction exceeds 10 bytes.

        byte v;
        if (_exactTimingEnabled && _hasPendingOpcode && _pendingOpcodeAddress == _state.IP)
        {
            v = _pendingOpcode;
            _hasPendingOpcode = false;
        }
        else
        {
            _hasPendingOpcode = false;
            v = _exactTimingEnabled ? ReadInstructionByte(currentCycleQueuePop) : ReadMem8(_state.CS, _state.IP, segmentRegister: Cpu80286SegmentRegister.CS, execute: true);
        }
        _instructionByteCount++;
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
            var remainingTransferCycles = RemainingPrefetchCycles();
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

        var address = PhysicalAddress(_state.CS, _state.IP, Cpu80286SegmentRegister.CS, execute: true);
        var busOffset = (_state.IP & 1) != 0 ? (ushort)(_state.IP - 1) : _state.IP;
        var busAddress = (uint)PhysicalAddress(_state.CS, busOffset, Cpu80286SegmentRegister.CS, execute: true);
        byte fetched = 0;
        for (var phase = 1; phase <= 4; phase++)
        {
            byte? data = null;
            if (phase == 3)
            {
                if ((_state.IP & 1) == 0)
                {
                    fetched = _bus.Read((uint)address);
                    var nextOffset = (ushort)(_state.IP + 1);
                    var nextByte = _bus.Read((uint)PhysicalAddress(_state.CS, nextOffset, Cpu80286SegmentRegister.CS, execute: true));
                    EnqueuePrefetchByte(_state.CS, nextOffset, nextByte);
                }
                else
                {
                    _ = _bus.Read(busAddress);
                    fetched = _bus.Read((uint)address);
                }
                data = fetched;
            }
            RecordMemoryBusTState(phase <= 2 ? "CODE" : "PASV", phase, busAddress, data);
        }
        return fetched;
    }

    internal ushort ReadImm16()
    {
        byte lo = ReadImm8();
        byte hi = ReadImm8();
        return (ushort)((hi << 8) | lo);
    }

    internal void Push16(ushort value)
    {
        _state.SP = (ushort)(_state.SP - 2);
        WriteMem16(_state.SS, _state.SP, value, segmentRegister: Cpu80286SegmentRegister.SS);
    }

    /// <summary>PUSH SP stores the value of SP from before the push on the 80286.</summary>
    private void PushSp()
    {
        ushort value = _state.SP;
        _state.SP = (ushort)(_state.SP - 2);
        WriteMem16(_state.SS, _state.SP, value, segmentRegister: Cpu80286SegmentRegister.SS);
    }

    internal ushort Pop16()
    {
        ushort value = ReadMem16(_state.SS, _state.SP, Cpu80286SegmentRegister.SS);
        _state.SP = (ushort)(_state.SP + 2);
        return value;
    }

    private static bool EvenParity(byte v) => (BitOperations.PopCount(v) & 1) == 0;

    // --- ModR/M decode ---
    // Operandy ModR/M są dekodowane do osobnego typu, aby zachować prosty interfejs metod.

    internal RmOperand DecodeRm(byte modrm, bool scheduleMemoryRead = false)
    {
        int mod = (modrm >> 6) & 3;
        int rm = modrm & 7;
        if (mod == 3)
        {
            return new RmOperand(rm);
        }

        ushort offset = ComputeEffectiveAddress(mod, rm, out ushort defaultSegment, scheduleMemoryRead);
        var defaultRole = mod == 0 && rm == 6 || rm is 0 or 1 or 4 or 5 or 7
            ? Cpu80286SegmentRegister.DS : Cpu80286SegmentRegister.SS;
        return new RmOperand(_segmentOverride ?? defaultSegment, offset,
            _segmentOverride is null ? defaultRole : _segmentOverrideRegister);
    }

    /// <summary>The 16-bit ModR/M effective-address table — see docs/emulation/archive/tasks/E24-cpu-80286.md
    /// for the full table this implements, including the mod=00,r/m=110 direct-address exception
    /// (no BP, just a raw disp16) handled as the first branch below.</summary>
    private ushort ComputeEffectiveAddress(int mod, int rm, out ushort defaultSegment, bool scheduleMemoryRead = false)
    {
        // EA-calculation cost table (docs/emulation/archive/tasks/E24-cpu-80286.md) — added here rather than
        // at each ModR/M-decoding call site, since every memory operand passes through exactly
        // once regardless of which instruction is decoding it. Segment-prefix cost is charged
        // when its byte is decoded, so implicit-memory instructions receive it too.
        if (mod == 0 && rm == 6)
        {
            defaultSegment = _state.DS;
            if (scheduleMemoryRead) ScheduleEuMemoryRead(6);
            AdvancePrefetchCycles(2);
            var low = ReadImm8();
            AdvancePrefetchCycles(1);
            var high = ReadImm8();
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
            if (scheduleMemoryRead) ScheduleEuMemoryRead(eaCost);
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
            if (scheduleMemoryRead) ScheduleEuMemoryRead(eaCost);
            AdvancePrefetchCycles(6);
        }
        else
        {
            if (scheduleMemoryRead) ScheduleEuMemoryRead(eaCost);
            AdvancePrefetchCycles(eaCost + 1);
        }
        _extraCyclesThisStep += eaCost;
        return baseSum;
    }

    internal byte ReadRm8(RmOperand op) => op.IsMemory ? ReadMem8(op.Segment, op.Offset, segmentRegister: op.SegmentRegister) : GetReg8(op.Register);

    internal void WriteRm8(RmOperand op, byte v, bool deferT4 = false)
    {
        if (op.IsMemory) WriteMem8(op.Segment, op.Offset, v, deferT4: deferT4, segmentRegister: op.SegmentRegister);
        else SetReg8(op.Register, v);
    }

    internal ushort ReadRm16(RmOperand op) => op.IsMemory ? ReadMem16(op.Segment, op.Offset, op.SegmentRegister) : GetReg16(op.Register);

    internal void WriteRm16(RmOperand op, ushort v, bool deferT4 = false)
    {
        if (op.IsMemory) WriteMem16(op.Segment, op.Offset, v, deferT4: deferT4, segmentRegister: op.SegmentRegister);
        else SetReg16(op.Register, v);
    }
}
