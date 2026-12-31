using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 real-mode integer execution and real-mode exception delivery.</summary>
public sealed partial class Cpu80386
{
    private int _extraCycles;
    private byte _pendingFaultVector;
    private string? _pendingFaultMessage;
    private ushort _pendingFaultErrorCode;

    private bool SetPendingFault(byte vector, string message, ushort errorCode = 0)
    {
        _pendingFaultVector = vector;
        _pendingFaultMessage = message;
        _pendingFaultErrorCode = errorCode;
        return false;
    }

    // perf-reviewed 2026-12-06: ICpuBatchRunner.StepBatch + CheckAlignment fast-path + AtBus IWideBus/Advance/batch scaling: Pc486DX2 20 M cycles (32-bit RAM loop @ 66 MHz, Release, best of 5): 1065.4 ms (18.77 M/s, 28.4%) -> 692.2 ms (28.89 M/s, 43.8%); Pc386 20 M cycles JMP $: 161.3 -> 129.5 ms.
    public CpuStepResult Step() => StepSlice(0);

    public CpuStepResult StepSlice() => StepSlice(0);

    public CpuStepResult StepSlice(int maxCycles)
    {
        try
        {
            return StepSliceCore(maxCycles);
        }
        catch (Cpu80386FaultException fault)
        {
            return HandleFault(fault.Vector, fault.Message, fault.ErrorCode);
        }
    }

    // perf-reviewed 2026-12-31 (H1+H2+H3): StepBatch reuses _cachedPhysCodePage/_cachedCodeBuffer, Unsafe.ReadUnaligned<ulong>, deferred TotalCycles; modeTag=3 real/V86 FastOp (Push/Pop/Mov Sreg, Leave16, RetFar16Real, LesLds16Real); 16-byte L1D-friendly TLB (1024 entries, split _tlbPteAddress) + TlbDirectRam + A20 FlushTlb.
    // Live Release FreeDOS/Jemm386 DIR C:\ /S >NUL (5s dotnet-trace): StepSliceCore 32.4% -> 14.7% (-54.7%), ExecuteControl 26.0% -> 12.7%, ExecuteControlRare 14.7% -> 9.2%, AtBus.Advance 78.6 -> 129.2 ms (+64.4% work/s). H4 (paged REP MOVS/STOS/SCASB) measured neutral/noise on DIR (14.7% -> 16.3%) and was reverted.
    // perf-reviewed 2026-12-07: 8192-entry 32-byte Direct-Mapped Pre-Decode Cache (64-bit RawBytes & ModeTag validation, hoisted mode invariants + active code-page buffer in StepBatch) + width-agnostic Lazy Flags + cached _cachedA20Enabled;
    // measured Pc486DX2 20M cycles @ 66 MHz (Release, best of 5): 32-bit RAM loop 653.4 ms (30.61 M cyc/s, 46.4%) -> 264.2 ms (75.71 M cyc/s, 114.7%, 40 B), V86 paged 669.6 ms (29.87 M cyc/s, 45.3%) -> 274.7 ms (72.79 M cyc/s, 110.3%, 40 B); Cpu80386 Step 175.1 -> 165.5 ms (0 B), Cpu80486 BSWAP Step 172.4 -> 159.1 ms (0 B).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        var cycles = 0;
        var state = State;
        if (LastFaultVector is not null)
        {
            LastFaultVector = null;
            LastFaultMessage = null;
        }
        RefreshA20();
        var a20 = _cachedA20Enabled;
        long fastCycles = 0;
        var activeLinearPage = uint.MaxValue;
        byte[]? activePageBuf = null;
        var activePageOffset = 0;
        uint activePhysPage = 0;
        uint pageStartEip = 0;
        uint pageSafeLimit = 0;
        uint csBase = 0;
        uint csLimit = 0;
        byte modeTag = 0;
        var pagingEnabled = false;
        var canRunFast = false;

        void RefreshFastMode()
        {
            if (_directRamBus is not null && _repeatContinuation is null && (state.SystemEflags & 0x10100u) == 0)
            {
                ref readonly var cs = ref state.SegmentCaches[1];
                if (cs.Valid && (cs.AccessRights & 0x18) == 0x18)
                {
                    csBase = cs.Base;
                    csLimit = cs.Limit;
                    pagingEnabled = (int)state.CR0 < 0;
                    modeTag = (state.CR0 & 1u) == 0 || (state.SystemEflags & 0x20000u) != 0
                        ? (byte)3
                        : cs.Default32Bit ? (byte)2 : (byte)1;
                    canRunFast = true;
                    return;
                }
            }
            canRunFast = false;
        }

        RefreshFastMode();
        ref var cacheBase = ref MemoryMarshal.GetArrayDataReference(_decodeCache);
        var coprocActive = _coprocessorActive;
        long coprocCyclesBase = 0;
        var eip = state.EIP;
        try
        {
            while (cycles < maxCycles)
            {
                if (state.PendingNmi || state.Halted || (state.PendingMaskableInterrupt && (state.SystemEflags & 0x200u) != 0 && !_interruptShadow))
                {
                    if (cycles > 0)
                    {
                        TotalCycles += fastCycles;
                        if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
                        halted = state.Halted;
                        return cycles;
                    }
                    goto Fallback;
                }
                if (!canRunFast || _interruptShadow)
                    goto Fallback;

                _interruptShadow = false;
                eip = state.EIP;
                ref var pageDataRef = ref Unsafe.NullRef<byte>();
                if (activePageBuf is not null)
                    pageDataRef = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(activePageBuf), activePageOffset);
                while (cycles < maxCycles)
                {
                    var pageOffset = unchecked(eip - pageStartEip);
                    if (activePageBuf is null || pageOffset > pageSafeLimit)
                    {
                        if (eip > csLimit) break;
                        var linearAddr = unchecked(csBase + eip);
                        pageOffset = linearAddr & 0xFFFu;
                        if (pageOffset > 0xFF0u) break;
                        var linearPage = linearAddr >> 12;
                        if (linearPage != activeLinearPage)
                        {
                            uint physPage;
                            if (!pagingEnabled)
                            {
                                physPage = linearAddr & 0xFFFFF000u;
                            }
                            else
                            {
                                var user = IsUserPagingMode;
                                physPage = (_codeTlbGeneration == _tlbGeneration && _codeTlbLinearPage == linearPage && _codeTlbUser == user)
                                    ? _codeTlbPhysicalPage
                                    : ResolvePagedCodePage(linearAddr, linearPage, user);
                            }
                            if (_cachedPhysCodePage != physPage || _cachedPhysCodeA20 != a20)
                                ResolveCodePageBuffer(physPage, a20);
                            if (_cachedCodeBuffer is { } cachedBuf)
                            {
                                activeLinearPage = linearPage;
                                activePageBuf = cachedBuf;
                                activePageOffset = _cachedCodePageOffset;
                                activePhysPage = physPage;
                                pageDataRef = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(cachedBuf), activePageOffset);
                            }
                            else
                            {
                                activeLinearPage = uint.MaxValue;
                                activePageBuf = null;
                                pageSafeLimit = 0;
                                break;
                            }
                        }
                        pageStartEip = unchecked(eip - pageOffset);
                        var remLimit = csLimit - pageStartEip;
                        if (remLimit >= 0xFF7u)
                            pageSafeLimit = 0xFF0u;
                        else if (remLimit >= 7u)
                            pageSafeLimit = remLimit - 7u;
                        else
                            break;
                        if (pageOffset > pageSafeLimit)
                            break;
                    }
                    var raw8 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref pageDataRef, (nint)pageOffset));
                    var physAddr = activePhysPage | pageOffset;
                    ref var insn = ref Unsafe.Add(ref cacheBase, (int)((physAddr ^ (physAddr >> 11)) & (DecodeCacheSize - 1)));
                    if (insn.ModeTag != modeTag || (raw8 & insn.ByteMask) != insn.RawBytes)
                    {
                        if (!TryPopulateDecodeCache(raw8, modeTag, ref insn))
                            break;
                    }
                    var execKind = insn.ExecKind;
                    if (execKind == (byte)FastOp.Fallback)
                    {
#if DEBUG
                        DebugDecodeFallbacks[(byte)raw8]++;
#endif
                        break;
                    }
                    var nextEip = unchecked(eip + insn.Length);
                    int insnCycles = insn.BaseCycles;
                    if (!ExecuteFastCore(in insn, ref nextEip, ref insnCycles))
                    {
                        state.EIP = eip;
                        TotalCycles += fastCycles;
                        if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
                        var faultRes = HandleFault(_pendingFaultVector, _pendingFaultMessage!, _pendingFaultErrorCode);
                        halted = faultRes.Halted;
                        return cycles + faultRes.Cycles;
                    }
                    eip = nextEip;
                    if (execKind >= (byte)FastOp.RetFar16Real)
                    {
                        csBase = state.SegmentCaches[1].Base;
                        csLimit = state.SegmentCaches[1].Limit;
                        activeLinearPage = uint.MaxValue;
                        activePageBuf = null;
                        pageSafeLimit = 0;
                    }
                    fastCycles += insnCycles;
                    cycles += insnCycles;
                }
                state.EIP = eip;
                if (cycles >= maxCycles)
                {
                    TotalCycles += fastCycles;
                    if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
                    halted = false;
                    return cycles;
                }
            Fallback:
#if DEBUG
                if (!canRunFast) DebugIneligibleFallbacks++;
#endif
                if (fastCycles != 0)
                {
                    TotalCycles += fastCycles;
                    if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
                    fastCycles = 0;
                    coprocCyclesBase = 0;
                }
                var step = StepSliceCore(maxCycles - cycles);
                a20 = _cachedA20Enabled;
                coprocActive = _coprocessorActive;
                activeLinearPage = uint.MaxValue;
                activePageBuf = null;
                pageSafeLimit = 0;
                cycles += step.Cycles;
                if (step.Halted || state.Shutdown || IsInstructionSliceContinuation)
                {
                    halted = step.Halted;
                    return cycles;
                }
                if (state.PendingNmi || (state.PendingMaskableInterrupt && (state.SystemEflags & 0x200u) != 0 && !_interruptShadow))
                {
                    halted = false;
                    return cycles;
                }
                RefreshFastMode();
            }
            TotalCycles += fastCycles;
            if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
            halted = false;
            return cycles;
        }
        catch (Cpu80386FaultException fault)
        {
            state.EIP = eip;
            TotalCycles += fastCycles;
            if (coprocActive && fastCycles != coprocCyclesBase) ElapseCoprocessor((int)(fastCycles - coprocCyclesBase));
            var faultResult = HandleFault(fault.Vector, fault.Message, fault.ErrorCode);
            halted = faultResult.Halted;
            return cycles + faultResult.Cycles;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private CpuStepResult StepSliceCore(int maxCycles)
    {
        if (LastFaultVector is not null)
        {
            LastFaultVector = null;
            LastFaultMessage = null;
        }
        RefreshA20();
        IsInstructionSliceContinuation = false;
        _extraCycles = 0;
        var blockedInterrupt = _interruptShadow;
        _interruptShadow = false;
        _setsInterruptShadow = false;
        var state = State;
        var sysEflags = state.SystemEflags;
        var suppressTrap = (sysEflags & 0x10000) != 0;

        if (state.PendingNmi || state.PendingMaskableInterrupt || state.Halted)
        {
            if (state.PendingNmi || (state.PendingMaskableInterrupt && (sysEflags & 0x200) != 0 && !blockedInterrupt))
            {
                _repeatContinuation = null;
                var nmi = state.PendingNmi;
                var vector = nmi ? (byte)2 : state.MaskableInterruptVector;
                if (nmi) state.PendingNmi = false; else state.PendingMaskableInterrupt = false;
                var interruptCycles = FaultOrInterruptCycles();
                DeliverInterrupt(vector, state.EIP, software: false);
                TotalCycles += interruptCycles;
                ElapseCoprocessor(interruptCycles);
                return new(interruptCycles, false);
            }
            if (state.Halted)
            {
                _repeatContinuation = null;
                var haltedCycles = maxCycles > 0 ? Math.Max(2, maxCycles & ~1) : 2;
                TotalCycles += haltedCycles;
                ElapseCoprocessor(haltedCycles);
                return new(haltedCycles, true);
            }
        }
        // perf-reviewed 2026-12-07: 1-entry paged code-page cache + 0x66 single-prefix fast-path + FPU idle skip + ref readonly segment cache + lean StepSliceCore;
        // measured Pc486DX2 20M cycles (Release, best of 5): V86 paged 805.0 ms (37.6%) -> 623.9 ms (32.06 M cyc/s, 48.6%), non-paged 654.2 ms (46.3%) -> 572.4 ms (34.94 M cyc/s, 52.9%), 40 B.
        var pagingEnabled = (int)state.CR0 < 0;
        Cpu80386Decoder decoder;
        ref readonly var code = ref state.SegmentCaches[1];
        if (_repeatContinuation is null && code.Valid && (code.AccessRights & 0x18) == 0x18 && state.EIP <= code.Limit)
        {
            var startEip = state.EIP;
            var codeBase = code.Base;
            IWideBus fetchBus;
            byte[]? pageBuffer = null;
            uint fetchBase;
            uint physStart = 0;
            if (!pagingEnabled)
            {
                fetchBus = _physicalBus;
                physStart = unchecked(codeBase + startEip);
                if ((physStart & 0xFFFu) <= 0xFF0u
                    && GetCodePageBuffer(physStart, startEip, out var bufBase) is { } buf)
                {
                    pageBuffer = buf;
                    fetchBase = bufBase;
                }
                else
                {
                    fetchBase = codeBase;
                }
            }
            else
            {
                var linearStart = unchecked(codeBase + startEip);
                if ((linearStart & 0xFFFu) <= 0xFF0u)
                {
                    var linearPage = linearStart >> 12;
                    var user = IsUserPagingMode;
                    var physPage = (_codeTlbGeneration == _tlbGeneration && _codeTlbLinearPage == linearPage && _codeTlbUser == user)
                        ? _codeTlbPhysicalPage
                        : ResolvePagedCodePage(linearStart, linearPage, user);
                    fetchBus = _physicalBus;
                    physStart = physPage | (linearStart & 0xFFFu);
                    if (GetCodePageBuffer(physStart, startEip, out var bufBase) is { } buf)
                    {
                        pageBuffer = buf;
                        fetchBase = bufBase;
                    }
                    else
                    {
                        fetchBase = unchecked(physPage - (linearStart & 0xFFFFF000u) + codeBase);
                    }
                }
                else
                {
                    fetchBus = _pagedLinearBus;
                    fetchBase = codeBase;
                }
            }
            var firstByte = pageBuffer is not null
                ? pageBuffer[(int)unchecked(fetchBase + startEip)]
                : fetchBus.Read(unchecked(fetchBase + startEip));
            if (Cpu80386Decoder.IsSimpleOpcode(firstByte))
            {
                var default32 = (state.CR0 & 1) != 0 && (sysEflags & 0x20000) == 0 && code.Default32Bit;
                decoder = new Cpu80386Decoder(
                    state,
                    fetchBus,
                    pageBuffer,
                    fetchBase,
                    Math.Min((ulong)code.Limit, (ulong)startEip + 14UL),
                    startEip,
                    (ulong)startEip + 1UL,
                    firstByte,
                    default32,
                    default32);
            }
            else if (firstByte == 0x66 && (ulong)startEip + 1UL <= code.Limit)
            {
                var secondByte = pageBuffer is not null
                    ? pageBuffer[(int)unchecked(fetchBase + startEip + 1u)]
                    : fetchBus.Read(unchecked(fetchBase + startEip + 1u));
                if (Cpu80386Decoder.IsSimpleOpcode(secondByte))
                {
                    var default32 = (state.CR0 & 1) != 0 && (sysEflags & 0x20000) == 0 && code.Default32Bit;
                    decoder = new Cpu80386Decoder(
                        state,
                        fetchBus,
                        pageBuffer,
                        fetchBase,
                        Math.Min((ulong)code.Limit, (ulong)startEip + 14UL),
                        startEip,
                        (ulong)startEip + 2UL,
                        secondByte,
                        !default32,
                        default32);
                }
                else if (!Cpu80386Decoder.TryDecodeFromFirstByte(
                    state, fetchBus, pageBuffer, fetchBase, code.Limit, code.Default32Bit, startEip, firstByte,
                    out decoder, out var faultMessage, out var faultErrorCode))
                {
                    return HandleFault(13, faultMessage!, faultErrorCode);
                }
            }
            else if (!Cpu80386Decoder.TryDecodeFromFirstByte(
                state,
                fetchBus,
                pageBuffer,
                fetchBase,
                code.Limit,
                code.Default32Bit,
                startEip,
                firstByte,
                out decoder,
                out var faultMessage,
                out var faultErrorCode))
            {
                return HandleFault(13, faultMessage!, faultErrorCode);
            }
        }
        else if (!Cpu80386Decoder.TryDecode(state, pagingEnabled ? _pagedLinearBus : _physicalBus, _repeatContinuation, out decoder, out var faultMessage, out var faultErrorCode))
        {
            _repeatContinuation = null;
            return HandleFault(13, faultMessage!, faultErrorCode);
        }
        _repeatContinuation = null;
        if (decoder.LockPrefix && !IsLockableMemoryOperation(decoder.Opcode, decoder.PeekByte()))
            return HandleFault(6, "LOCK bez operandu pamięciowego modyfikowanego przez instrukcję.", 0);
        if (!ExecuteControl(ref decoder, maxCycles))
            return HandleFault(_pendingFaultVector, _pendingFaultMessage!, _pendingFaultErrorCode);
        var instructionCycles = (decoder.Opcode < 0x100 ? _baseOpcodeCycles[decoder.Opcode] + _extraCycles : InstructionCycles(in decoder)) + _coprocessorCycles;
        if (suppressTrap) state.ClearSystemFlags(0x10000u); // PRM 12.3: successful ordinary instructions clear RF.
        state.EIP = IsInstructionSliceContinuation ? decoder.StartEip : decoder.NextEip;
        if (IsInstructionSliceContinuation) _repeatContinuation = decoder.CaptureRepeatContinuation();
        if (_setsInterruptShadow) _interruptShadow = true;
        if ((state.SystemEflags & 0x100) != 0 && !suppressTrap)
        {
            _repeatContinuation = null;
            var trapCycles = FaultOrInterruptCycles();
            DeliverInterrupt(1, state.EIP, software: false);
            TotalCycles += instructionCycles + trapCycles;
            ElapseCoprocessor(instructionCycles + trapCycles);
            return new(instructionCycles + trapCycles, false);
        }
        TotalCycles += instructionCycles;
        ElapseCoprocessor(instructionCycles);
        return new(instructionCycles, state.Halted);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte[]? GetCodePageBuffer(uint physAddr, uint startEip, out uint bufBase)
    {
        if (_directRamBus is null)
        {
            bufBase = 0;
            return null;
        }
        var physPage = physAddr & 0xFFFFF000u;
        var a20 = _cachedA20Enabled;
        if (_cachedPhysCodePage != physPage || _cachedPhysCodeA20 != a20)
            ResolveCodePageBuffer(physPage, a20);
        if (_cachedCodeBuffer is { } buffer)
        {
            bufBase = unchecked((uint)_cachedCodePageOffset + (physAddr & 0xFFFu) - startEip);
            return buffer;
        }
        bufBase = 0;
        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ResolveCodePageBuffer(uint physPage, bool a20)
    {
        if (_directRamBus!.TryGetCodePage(physPage, out var buf, out var off))
        {
            _cachedPhysCodePage = physPage;
            _cachedPhysCodeA20 = a20;
            _cachedCodeBuffer = buf;
            _cachedCodePageOffset = off;
        }
        else
        {
            _cachedPhysCodePage = uint.MaxValue;
            _cachedCodeBuffer = null;
        }
    }

    // Intel i486 Data Sheet Table 10.1 (real=26, PM same=44, PM inter/V86=71); Intel 80386 PRM Ch. 17 (50 baseline).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FaultOrInterruptCycles() => !_is486
        ? 50
        : (State.CR0 & 1) == 0
            ? 26
            : (State.SystemEflags & 0x20000) != 0 || CurrentPrivilegeLevel > 0 ? 71 : 44;

    private CpuStepResult HandleFault(byte vector, string message, ushort errorCode)
    {
        LastFaultVector = vector;
        LastFaultMessage = message;
        var faultCycles = FaultOrInterruptCycles();
        if ((State.CR0 & 1) != 0)
        {
            DeliverProtectedFault(vector, message, errorCode);
            TotalCycles += faultCycles;
            ElapseCoprocessor(faultCycles);
            return new(faultCycles, State.Halted);
        }
        DeliverRealModeFault(vector);
        TotalCycles += faultCycles;
        ElapseCoprocessor(faultCycles);
        return new(faultCycles, false);
    }

    private void DeliverRealModeInterrupt(byte vector, ushort returnIp)
    {
        var entry = (uint)vector * 4;
        if (entry + 3 > State.IdtrLimit) throw new NotSupportedException("Wektor poza IDTR; zagnieżdżone wyjątki wymagają I302.");
        var stack = State.SP;
        for (var i = 0; i < 3; i++)
        {
            stack = unchecked((ushort)(stack - 2));
            CheckedAddress(Cpu80386SegmentRegister.SS, stack, 16);
        }
        var ip = LinearBus.ReadWord(State.IdtrBase + entry);
        var cs = LinearBus.ReadWord(State.IdtrBase + entry + 2);
        Push(State.Flags, 16); Push(State.CS, 16); Push(returnIp, 16);
        State.ClearSystemFlags(0x00010300u);
        LoadRealSegment(1, cs); State.EIP = ip; State.Halted = false;
    }

    private static uint Immediate(ref Cpu80386Decoder decoder, int width) => width == 8 ? decoder.ReadByte() : decoder.ReadImmediate();

    private bool IsLockableMemoryOperation(ushort opcode, byte modRm)
    {
        if ((modRm >> 6) == 3) return false;
        var extension = (modRm >> 3) & 7;
        if (opcode <= 0x3F) return (opcode & 7) <= 1 && (opcode & 0xF8) <= 0x30;
        if (opcode is 0x86 or 0x87) return true;
        if (opcode is 0x80 or 0x81 or 0x82 or 0x83) return extension != 7;
        if (opcode is 0xF6 or 0xF7) return extension is 2 or 3;
        if (opcode == 0xFE || opcode == 0xFF) return extension is 0 or 1;
        if (_is486 && opcode is 0x0FC0 or 0x0FC1 or 0x0FB0 or 0x0FB1) return true;
        return opcode is 0x0FAB or 0x0FB3 or 0x0FBB || opcode == 0x0FBA && extension is >= 5 and <= 7;
    }

    private bool ExecuteControl(ref Cpu80386Decoder decoder, int maxCycles)
    {
        var op = decoder.Opcode;
        var wide = decoder.OperandSize32 ? 32 : 16;
        if (op >= 0x100)
        {
            if (op is >= 0x0F80 and <= 0x0F8F)
            {
                var displacement = wide == 32 ? (int)decoder.ReadDword() : (short)decoder.ReadWord();
                if (Condition(op & 15))
                {
                    _extraCycles = _is486 ? 2 : 4;
                    decoder.SetNextEip(unchecked(decoder.NextEip + (uint)displacement));
                }
                return true;
            }
            ExecuteExtended(ref decoder);
            return true;
        }
        switch (op)
        {
            case 0x00: case 0x01: case 0x02: case 0x03: case 0x04: case 0x05:
            case 0x08: case 0x09: case 0x0A: case 0x0B: case 0x0C: case 0x0D:
            case 0x10: case 0x11: case 0x12: case 0x13: case 0x14: case 0x15:
            case 0x18: case 0x19: case 0x1A: case 0x1B: case 0x1C: case 0x1D:
            case 0x20: case 0x21: case 0x22: case 0x23: case 0x24: case 0x25:
            case 0x28: case 0x29: case 0x2A: case 0x2B: case 0x2C: case 0x2D:
            case 0x30: case 0x31: case 0x32: case 0x33: case 0x34: case 0x35:
            case 0x38: case 0x39: case 0x3A: case 0x3B: case 0x3C: case 0x3D:
                return ExecuteAluOpcode(ref decoder, op, wide);
            case 0x40: case 0x41: case 0x42: case 0x43:
            case 0x44: case 0x45: case 0x46: case 0x47:
            {
                var register = op & 7;
                WriteRegister(register, wide, Increment(ReadRegister(register, wide), wide, false));
                return true;
            }
            case 0x48: case 0x49: case 0x4A: case 0x4B:
            case 0x4C: case 0x4D: case 0x4E: case 0x4F:
            {
                var register = op & 7;
                WriteRegister(register, wide, Increment(ReadRegister(register, wide), wide, true));
                return true;
            }
            case 0x50: case 0x51: case 0x52: case 0x53:
            case 0x54: case 0x55: case 0x56: case 0x57:
                return TryPush(ReadRegister(op & 7, wide), wide);
            case 0x58: case 0x59: case 0x5A: case 0x5B:
            case 0x5C: case 0x5D: case 0x5E: case 0x5F:
            {
                if (!TryPop(wide, out var popped)) return false;
                WriteRegister(op & 7, wide, popped);
                return true;
            }
            case 0x70: case 0x71: case 0x72: case 0x73:
            case 0x74: case 0x75: case 0x76: case 0x77:
            case 0x78: case 0x79: case 0x7A: case 0x7B:
            case 0x7C: case 0x7D: case 0x7E: case 0x7F:
            {
                var displacement = (sbyte)decoder.ReadByte();
                if (Condition(op & 15))
                {
                    _extraCycles = _is486 ? 2 : 4;
                    decoder.SetNextEip(unchecked(decoder.NextEip + (uint)displacement));
                }
                return true;
            }
            case 0x80: case 0x81: case 0x82: case 0x83:
            {
                var operand = decoder.DecodeModRm();
                var width = op is 0x80 or 0x82 ? 8 : wide;
                var source = op == 0x83 ? unchecked((uint)(sbyte)decoder.ReadByte()) & WidthMask(width) : Immediate(ref decoder, width);
                if (!TryReadOperand(operand, width, out var left)) return false;
                return ExecuteAluToOperand(operand, width, operand.Reg, left, source);
            }
            case 0x84: case 0x85:
            {
                var operand = decoder.DecodeModRm();
                var width = op == 0x84 ? 8 : wide;
                if (!TryReadOperand(operand, width, out var left)) return false;
                Alu(4, left, ReadRegister(operand.Reg, width), width);
                return true;
            }
            case 0x88: case 0x89: case 0x8A: case 0x8B:
            {
                var operand = decoder.DecodeModRm();
                var width = (op & 1) == 0 ? 8 : wide;
                if ((op & 2) != 0)
                {
                    if (!TryReadOperand(operand, width, out var val)) return false;
                    WriteRegister(operand.Reg, width, val);
                    return true;
                }
                return TryWriteOperand(operand, width, ReadRegister(operand.Reg, width));
            }
            case 0x8D:
            {
                var operand = decoder.DecodeModRm();
                if (operand.IsRegister) return SetPendingFault(6, "LEA wymaga operandu pamięciowego.");
                WriteRegister(operand.Reg, wide, operand.Offset);
                return true;
            }
            case 0x90: return true;
            case 0x91: case 0x92: case 0x93:
            case 0x94: case 0x95: case 0x96: case 0x97:
            {
                var register = op & 7; var accumulator = ReadRegister(0, wide); var other = ReadRegister(register, wide);
                WriteRegister(0, wide, other); WriteRegister(register, wide, accumulator); return true;
            }
            case 0xA0: case 0xA1: case 0xA2: case 0xA3:
            {
                var width = (op & 1) == 0 ? 8 : wide;
                var offset = decoder.ReadAddress();
                var segment = decoder.SegmentOverride == Cpu80386SegmentRegister.None ? Cpu80386SegmentRegister.DS : decoder.SegmentOverride;
                var operand = new Cpu80386RmOperand(0, false, 0, segment, offset);
                if ((op & 2) == 0)
                {
                    if (!TryReadOperand(operand, width, out var val)) return false;
                    WriteRegister(0, width, val);
                    return true;
                }
                return TryWriteOperand(operand, width, ReadRegister(0, width));
            }
            case 0xA4: case 0xA5: case 0xA6: case 0xA7:
            case 0xAA: case 0xAB: case 0xAC: case 0xAD: case 0xAE: case 0xAF:
            case 0x6C: case 0x6D: case 0x6E: case 0x6F:
                return ExecuteString(ref decoder, op, maxCycles);
            case 0xA8: case 0xA9:
            {
                var width = op == 0xA8 ? 8 : wide;
                var source = Immediate(ref decoder, width);
                Alu(4, ReadRegister(0, width), source, width);
                return true;
            }
            case 0xB0: case 0xB1: case 0xB2: case 0xB3:
            case 0xB4: case 0xB5: case 0xB6: case 0xB7:
                WriteRegister(op & 7, 8, decoder.ReadByte());
                return true;
            case 0xB8: case 0xB9: case 0xBA: case 0xBB:
            case 0xBC: case 0xBD: case 0xBE: case 0xBF:
                WriteRegister(op & 7, wide, decoder.ReadImmediate());
                return true;
            case 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3:
            {
                var operand = decoder.DecodeModRm();
                var width = (op & 1) == 0 ? 8 : wide;
                var count = op is 0xC0 or 0xC1 ? decoder.ReadByte() : op is 0xD0 or 0xD1 ? 1 : State.CL;
                if (!TryReadOperand(operand, width, out var source)) return false;
                var operation = operand.Reg == 6 ? 4 : operand.Reg;
                var result = Shift(operation, source, width, count);
                if ((count & 31) != 0) return TryWriteOperand(operand, width, result);
                return true;
            }
            case 0xC2 or 0xC3:
            {
                var adjust = op == 0xC2 ? decoder.ReadWord() : 0;
                var sp = StackPointer;
                if (!TryReadStack(sp, wide, out var ip)) return false;
                if (ip > State.CsCache.Limit) return SetPendingFault(13, "Powrót przekracza limit CS.");
                var stackMask = StackAddressMask;
                SetStackPointer(unchecked((sp + (uint)((wide >> 3) + adjust)) & stackMask));
                decoder.SetNextEipExact(ip);
                return true;
            }
            case 0xC6 or 0xC7:
            {
                var operand = decoder.DecodeModRm();
                if (operand.Reg != 0) return SetPendingFault(6, "Nieprawidłowe rozszerzenie MOV immediate.");
                var width = op == 0xC6 ? 8 : wide;
                var source = Immediate(ref decoder, width);
                return TryWriteOperand(operand, width, source);
            }
            case 0xE8:
            {
                var displacement = wide == 32 ? (int)decoder.ReadDword() : (short)decoder.ReadWord();
                var next = decoder.NextEip;
                if (!TryPush(next, wide)) return false;
                decoder.SetNextEip(unchecked(next + (uint)displacement));
                return true;
            }
            case 0xE9: case 0xEB:
            {
                var displacement = op == 0xEB ? (sbyte)decoder.ReadByte() : wide == 32 ? (int)decoder.ReadDword() : (short)decoder.ReadWord();
                decoder.SetNextEip(unchecked(decoder.NextEip + (uint)displacement));
                return true;
            }
            case 0xFE or 0xFF:
            {
                var operand = decoder.DecodeModRm();
                var width = op == 0xFE ? 8 : wide;
                if (operand.Reg <= 1)
                {
                    if (!TryReadOperand(operand, width, out var val)) return false;
                    var decrement = operand.Reg == 1;
                    var result = (decrement ? unchecked(val - 1) : unchecked(val + 1)) & WidthMask(width);
                    if (!TryWriteOperand(operand, width, result)) return false;
                    State.SetLazyIncDec(val, result, (byte)(32 - width), decrement ? LazyFlagOp.Dec : LazyFlagOp.Inc);
                    return true;
                }
                if (op == 0xFF && operand.Reg is 2 or 4 or 6)
                {
                    if (!TryReadOperand(operand, width, out var target)) return false;
                    if (operand.Reg == 2 && !TryPush(decoder.NextEip, width)) return false;
                    if (operand.Reg == 6) return TryPush(target, width);
                    decoder.SetNextEip(target);
                    return true;
                }
                return ExecuteFarGroupFF(ref decoder, in operand, wide);
            }
            default:
                return ExecuteControlRare(ref decoder, op, wide);
        }
    }

    private bool ExecuteFarGroupFF(ref Cpu80386Decoder decoder, in Cpu80386RmOperand operand, int wide)
    {
        if (operand.Reg is 3 or 5 && !operand.IsRegister)
        {
            var wrapsPointer = WrapsRealModeFarPointer(decoder.AddressSize32, operand.Offset, wide);
            uint target, cs;
            if (wrapsPointer)
            {
                target = ReadWrappedPointer(operand, 0, wide);
                cs = ReadWrappedPointer(operand, (uint)(wide >> 3), 16);
            }
            else
            {
                if (!TryReadOperand(operand, wide, out target)) return false;
                if (!TryReadOperand(operand with { Offset = unchecked(operand.Offset + (uint)(wide >> 3)) }, 16, out cs)) return false;
            }
            if (operand.Reg == 3 && (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0)
            {
                CallProtectedFar((ushort)cs, decoder.NextEip, wide, target);
                decoder.SetNextEipExact(State.EIP);
                return true;
            }
            if (operand.Reg == 5 && (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0
                && TryReadDescriptor((ushort)cs, out var taskDescriptor, out var taskType, out _) && taskType == 9)
            {
                var taskDpl = (taskDescriptor.AccessRights >> 5) & 3;
                if (CurrentPrivilegeLevel > taskDpl || ((ushort)cs & 3) > taskDpl)
                    return SetPendingFault(13, "TSS blokuje bezpośredni JMP.", SelectorErrorCode((ushort)cs));
                SwitchTask((ushort)cs, nested: false, returning: false, savedEip: decoder.NextEip);
                decoder.SetNextEipExact(State.EIP);
                return true;
            }
            if (operand.Reg == 3 && (!TryPush(State.CS, wide) || !TryPush(decoder.NextEip, wide))) return false;
            if (operand.Reg == 5 && (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0)
                LoadProtectedCodeSegment((ushort)cs, target);
            else LoadRealSegment(1, (ushort)cs);
            decoder.SetNextEipExact(target);
            return true;
        }
        return SetPendingFault(6, "Nieprawidłowe rozszerzenie FF.");
    }

    private bool ExecuteControlRare(ref Cpu80386Decoder decoder, ushort op, int wide)
    {
        switch ((byte)op)
        {
            case 0x86 or 0x87:
            {
                var operand = decoder.DecodeModRm();
                var width = op == 0x86 ? 8 : wide;
                if (!TryReadOperand(operand, width, out var destination)) return false;
                var source = ReadRegister(operand.Reg, width);
                if (!TryWriteOperand(operand, width, source)) return false;
                WriteRegister(operand.Reg, width, destination);
                return true;
            }
            case 0x8C or 0x8E:
            {
                var operand = decoder.DecodeModRm();
                if (operand.Reg > 5 || (op == 0x8E && operand.Reg == 1))
                    return SetPendingFault(6, "Niedozwolony numer segmentu MOV.");
                if (op == 0x8C)
                {
                    var selector = SegmentSelector(operand.Reg);
                    if (operand.IsRegister && wide == 32) { WriteRegister(operand.RegisterIndex, 32, selector); return true; }
                    return TryWriteOperand(operand, 16, selector);
                }
                if (!TryReadOperand(operand, 16, out var segVal)) return false;
                LoadSegment(operand.Reg, (ushort)segVal);
                if (operand.Reg == 2) _setsInterruptShadow = true;
                return true;
            }
            case 0x8F:
            {
                var operand = decoder.DecodeModRm();
                if (operand.Reg != 0) return SetPendingFault(6, "Nieprawidłowe rozszerzenie POP r/m.");
                var oldSp = StackPointer;
                var newSp = unchecked((oldSp + (uint)(wide >> 3)) & StackAddressMask);
                if (!TryReadStack(oldSp, wide, out var value)) return false;
                var destination = operand;
                if (!operand.IsRegister && operand.UsesStackPointerBase)
                    destination = operand with { Offset = unchecked(operand.Offset + newSp - oldSp) };
                if (!destination.IsRegister && !TryCheckedAddress(destination.Segment, destination.Offset, wide, write: false, out _))
                    return false;
                if (destination.IsRegister) SetStackPointer(newSp);
                if (!TryWriteOperand(destination, wide, value)) return false;
                if (!destination.IsRegister) SetStackPointer(newSp);
                return true;
            }
            case 0x98:
                if (wide == 32) State.EAX = unchecked((uint)(int)(short)State.AX);
                else State.AX = unchecked((ushort)(short)(sbyte)State.AL);
                return true;
            case 0x99:
                if (wide == 32) State.EDX = (State.EAX & 0x80000000) != 0 ? uint.MaxValue : 0;
                else State.DX = (State.AX & 0x8000) != 0 ? ushort.MaxValue : (ushort)0;
                return true;
            case 0x9B:
                if ((State.CR0 & 0x0A) == 0x0A)
                    return SetPendingFault(7, "CR0.MP i CR0.TS blokują instrukcję WAIT.");
                if (_pendingNativeFpuError && NativeFpuErrorsEnabled)
                {
                    _pendingNativeFpuError = false;
                    return SetPendingFault(16, "Błąd arytmetyczny koprocesora (#MF).");
                }
                _coprocessorCycles += _coprocessor?.DrainBusyCycles() ?? 0;
                return true;
            case 0x9C:
                if ((State.SystemEflags & 0x20000) != 0 && ((State.SystemEflags >> 12) & 3) < 3)
                    return SetPendingFault(13, "PUSHF w V86 wymaga IOPL 3.");
                return TryPush(State.RawEflags, wide);
            case 0x9D:
            {
                var currentCpl = CurrentPrivilegeLevel;
                var iopl = (State.SystemEflags >> 12) & 3;
                if ((State.SystemEflags & 0x20000) != 0 && iopl < 3)
                    return SetPendingFault(13, "POPF w V86 wymaga IOPL 3.");
                if (!TryPop(wide, out var flags)) return false;
                var mask = wide == 32 ? State.EflagsMask : State.EflagsMask & 0xFFFFu;
                if (wide == 32)
                    mask &= ~0x30000u; // Intel 386/486 PRM: POPFD never modifies VM (17) or RF (16).
                if ((State.CR0 & 1) == 0) State.EFLAGS = (State.RawEflags & ~mask) | (flags & mask);
                else
                {
                    if (currentCpl != 0) mask &= ~0x3000u;
                    if (currentCpl > iopl) mask &= ~0x200u;
                    State.EFLAGS = (State.RawEflags & ~mask) | (flags & mask) | 2;
                }
                return true;
            }
            case 0x9E: State.RawEflags = (State.RawEflags & ~0xD5u) | (uint)(State.AH & 0xD5) | 2; return true;
            case 0x9F: State.AH = (byte)((State.RawEflags & 0xD5) | 2); return true;
            case 0xC4 or 0xC5:
            {
                var operand = decoder.DecodeModRm();
                if (operand.IsRegister) return SetPendingFault(6, "LES/LDS wymaga operandu pamięciowego.");
                var wrapsAlignedPointer = ((State.CR0 & 1) == 0 || (State.SystemEflags & 0x20000) != 0)
                    && WrapsRealModeFarPointer(decoder.AddressSize32, operand.Offset, wide);
                uint offset, selector;
                if (wrapsAlignedPointer)
                {
                    offset = ReadWrappedPointer(operand, 0, wide);
                    selector = ReadWrappedPointer(operand, (uint)(wide >> 3), 16);
                }
                else
                {
                    if (!TryCheckedAddress(operand.Segment, operand.Offset, wide + 16, write: false, out _)) return false;
                    if (!TryReadOperand(operand, wide, out offset)) return false;
                    if (!TryReadOperand(operand with { Offset = operand.Offset + (uint)(wide >> 3) }, 16, out selector)) return false;
                }
                LoadSegment(op == 0xC4 ? 0 : 3, (ushort)selector);
                WriteRegister(operand.Reg, wide, offset);
                return true;
            }
            case 0xC8: return TryExecuteEnter(ref decoder, wide);
            case 0xC9:
            {
                if ((State.CR0 & 1) != 0)
                {
                    var protectedFrame = wide == 32 ? State.EBP : State.BP;
                    if (!TryReadStack(protectedFrame, wide, out var protectedValue)) return false;
                    SetStackPointer(unchecked((protectedFrame + (uint)(wide >> 3)) & StackAddressMask));
                    if (wide == 32) State.EBP = protectedValue; else State.BP = (ushort)protectedValue;
                    return true;
                }
                var frame = State.BP;
                if (!TryReadStack(frame, wide, out var value)) return false;
                State.SP = unchecked((ushort)(frame + (wide >> 3)));
                if (wide == 32) State.EBP = value; else State.BP = (ushort)value;
                return true;
            }
            case 0xCA or 0xCB:
            {
                var adjust = op == 0xCA ? decoder.ReadWord() : 0;
                if ((State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0) { ReturnProtectedFar(ref decoder, wide, (ushort)adjust); return true; }
                var sp = StackPointer;
                if (!TryReadStack(sp, wide, out var ip)) return false;
                if (!TryReadStack(unchecked((ushort)(sp + (wide >> 3))), wide, out var cs)) return false;
                if (ip > 0xFFFF) return SetPendingFault(13, "Powrót daleki przekracza limit CS.");
                SetStackPointer(unchecked((sp + (uint)(2 * (wide >> 3) + adjust)) & StackAddressMask));
                LoadRealSegment(1, (ushort)cs);
                decoder.SetNextEipExact(ip);
                return true;
            }
            case 0xCC:
                if (!TryDeliverInterrupt(3, decoder.NextEip, software: true)) return false;
                decoder.SetNextEipExact(State.EIP);
                return true;
            case 0xCD:
                if (!TryDeliverInterrupt(decoder.ReadByte(), decoder.NextEip, software: true)) return false;
                decoder.SetNextEipExact(State.EIP);
                return true;
            case 0xCE:
                if (State.GetOverflowFlag())
                {
                    if (!TryDeliverInterrupt(4, decoder.NextEip, software: true)) return false;
                    decoder.SetNextEipExact(State.EIP);
                    _extraCycles += (State.CR0 & 1) != 0 ? (_is486 ? 27 : 34) : (_is486 ? 25 : 32);
                }
                return true;
            case 0xCF:
            {
                if ((State.CR0 & 1) != 0)
                {
                    if ((State.SystemEflags & 0x20000) == 0 && (State.SystemEflags & 0x4000) != 0)
                    {
                        if (!State.TrCache.Valid || State.TrCache.Limit < 1)
                            return SetPendingFault(10, "Bieżący TSS nie ma backlink.", SelectorErrorCode(State.TrSelector));
                        var backlink = LinearBus.ReadWord(State.TrCache.Base);
                        SwitchTask(backlink, nested: false, returning: true, savedEip: State.EIP);
                        decoder.SetNextEipExact(State.EIP);
                        return true;
                    }
                    return ExecuteProtectedIret(ref decoder, wide);
                }
                var sp = StackPointer;
                if (!TryReadStack(sp, wide, out var ip)) return false;
                if (!TryReadStack(unchecked((ushort)(sp + (wide >> 3))), wide, out var cs)) return false;
                if (!TryReadStack(unchecked((ushort)(sp + 2 * (wide >> 3))), wide, out var flags)) return false;
                if (ip > 0xFFFF) return SetPendingFault(13, "IRET przekracza limit CS.");
                SetStackPointer(unchecked((sp + (uint)(3 * (wide >> 3))) & StackAddressMask));
                LoadRealSegment(1, (ushort)cs);
                State.EFLAGS = wide == 32 ? flags : (State.RawEflags & 0xFFFF0000) | (ushort)flags;
                decoder.SetNextEipExact(ip);
                return true;
            }
            case 0xD4:
            {
                var radix = decoder.ReadByte();
                if (radix == 0) return SetPendingFault(0, "Dzielenie w AAM przez zero.");
                var value = State.AL;
                State.AH = (byte)(value / radix);
                State.AL = (byte)(value % radix);
                SetResultFlags(State.AL, 8);
                return true;
            }
            case 0xD5:
            {
                var radix = decoder.ReadByte();
                State.AL = unchecked((byte)(State.AL + State.AH * radix));
                State.AH = 0;
                SetResultFlags(State.AL, 8);
                return true;
            }
            case 0xD6: State.AL = Flag(CarryFlag) ? (byte)0xFF : (byte)0; return true;
            case 0xD7:
            {
                var offset = decoder.AddressSize32 ? unchecked(State.EBX + State.AL) : unchecked((ushort)(State.BX + State.AL));
                var seg = decoder.SegmentOverride == Cpu80386SegmentRegister.None ? Cpu80386SegmentRegister.DS : decoder.SegmentOverride;
                if (!TryCheckedAddress(seg, offset, 8, write: false, out var addr)) return false;
                State.AL = LinearBus.Read(addr);
                return true;
            }
            case >= 0xD8 and <= 0xDF: ExecuteCoprocessor(ref decoder); return true;
            case 0xE0: case 0xE1: case 0xE2: case 0xE3:
            {
                var count = decoder.AddressSize32 ? State.ECX : State.CX;
                if (op != 0xE3)
                {
                    count = decoder.AddressSize32 ? unchecked(count - 1) : unchecked((ushort)(count - 1));
                    if (decoder.AddressSize32) State.ECX = count; else State.CX = (ushort)count;
                }
                var zero = State.GetZeroFlag();
                var take = op switch { 0xE0 => count != 0 && !zero, 0xE1 => count != 0 && zero, 0xE2 => count != 0, _ => count == 0 };
                var displacement = (sbyte)decoder.ReadByte();
                if (take) decoder.SetNextEip(unchecked(decoder.NextEip + (uint)displacement));
                return true;
            }
            case 0xE4 or 0xE5 or 0xE6 or 0xE7 or 0xEC or 0xED or 0xEE or 0xEF:
            {
                var width = (op & 1) == 0 ? 8 : wide;
                var port = op < 0xEC ? decoder.ReadByte() : State.DX;
                if ((op & 2) == 0)
                {
                    if (!TryInput(port, width, out var ioVal)) return false;
                    WriteRegister(0, width, ioVal);
                    return true;
                }
                return TryOutput(port, width, ReadRegister(0, width));
            }
            case 0x9A or 0xEA:
            {
                var target = decoder.ReadImmediate(); var cs = decoder.ReadWord();
                if (op == 0x9A && (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0)
                {
                    CallProtectedFar(cs, decoder.NextEip, wide, target);
                    decoder.SetNextEipExact(State.EIP);
                    return true;
                }
                if (op == 0xEA && (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0
                    && TryReadDescriptor(cs, out var taskDescriptor, out var taskType, out _) && taskType == 9)
                {
                    var taskDpl = (taskDescriptor.AccessRights >> 5) & 3;
                    if (CurrentPrivilegeLevel > taskDpl || (cs & 3) > taskDpl)
                        return SetPendingFault(13, "TSS blokuje bezpośredni JMP.", SelectorErrorCode(cs));
                    SwitchTask(cs, nested: false, returning: false, savedEip: decoder.NextEip);
                    decoder.SetNextEipExact(State.EIP);
                    return true;
                }
                if (op == 0x9A) { if (!TryPush(State.CS, wide) || !TryPush(decoder.NextEip, wide)) return false; }
                if ((State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0) LoadProtectedCodeSegment(cs, target);
                else LoadRealSegment(1, cs);
                decoder.SetNextEipExact(target);
                return true;
            }
            case 0xF4:
                if ((State.CR0 & 1) != 0 && CurrentPrivilegeLevel != 0)
                    return SetPendingFault(13, "HLT wymaga CPL 0.");
                State.Halted = true;
                return true;
            case 0xF5: State.ToggleCarryFlag(); return true;
            case 0xF6 or 0xF7:
            {
                var operand = decoder.DecodeModRm();
                var width = op == 0xF6 ? 8 : wide;
                var immediate = operand.Reg is 0 or 1 ? Immediate(ref decoder, width) : 0;
                if (!TryReadOperand(operand, width, out var source)) return false;
                switch (operand.Reg)
                {
                    case 0 or 1: Alu(4, source, immediate, width); return true;
                    case 2: return TryWriteOperand(operand, width, ~source & WidthMask(width));
                    case 3: return ExecuteAluToOperand(operand, width, 5, 0, source);
                    case 4: Multiply(source, width, false); return true;
                    case 5: Multiply(source, width, true); return true;
                    case 6: Divide(source, width, false); return true;
                    case 7: Divide(source, width, true); return true;
                    default: return true;
                }
            }
            case 0xF8: State.SetCarryFlag(false); return true;
            case 0xF9: State.SetCarryFlag(true); return true;
            case 0xFA:
                if ((State.CR0 & 1) != 0 && CurrentPrivilegeLevel > ((State.SystemEflags >> 12) & 3))
                    return SetPendingFault(13, "CLI wymaga CPL <= IOPL.");
                State.ClearSystemFlags(0x200u); return true;
            case 0xFB:
                if ((State.CR0 & 1) != 0 && CurrentPrivilegeLevel > ((State.SystemEflags >> 12) & 3))
                    return SetPendingFault(13, "STI wymaga CPL <= IOPL.");
                State.SetSystemFlags(0x200u); _setsInterruptShadow = true; return true;
            case 0xFC: State.ClearSystemFlags(0x400u); return true;
            case 0xFD: State.SetSystemFlags(0x400u); return true;
            case 0x06: return TryPush(State.ES, wide);
            case 0x0E: return TryPush(State.CS, wide);
            case 0x16: return TryPush(State.SS, wide);
            case 0x1E: return TryPush(State.DS, wide);
            case 0x07: { if (!TryPopSegment(wide, out var s)) return false; LoadSegment(0, (ushort)s); return true; }
            case 0x17: { if (!TryPopSegment(wide, out var s)) return false; LoadSegment(2, (ushort)s); _setsInterruptShadow = true; return true; }
            case 0x1F: { if (!TryPopSegment(wide, out var s)) return false; LoadSegment(3, (ushort)s); return true; }
            case 0x27: case 0x2F:
            {
                var oldAl = State.AL;
                var oldCarry = Flag(CarryFlag);
                var carry = oldCarry;
                if ((oldAl & 0x0F) > 9 || Flag(AuxiliaryFlag))
                {
                    State.AL = unchecked((byte)(State.AL + (op == 0x27 ? 6 : -6)));
                    if (op == 0x27) carry |= oldAl > 0xF9;
                    else carry |= oldAl < 6;
                    SetFlag(AuxiliaryFlag, true);
                }
                else SetFlag(AuxiliaryFlag, false);
                if (oldAl > 0x99 || oldCarry)
                {
                    State.AL = unchecked((byte)(State.AL + (op == 0x27 ? 0x60 : -0x60)));
                    carry = true;
                }
                SetFlag(CarryFlag, carry);
                SetResultFlags(State.AL, 8);
                return true;
            }
            case 0x37: case 0x3F:
            {
                if ((State.AL & 0x0F) > 9 || Flag(AuxiliaryFlag))
                {
                    State.AX = unchecked((ushort)(State.AX + (op == 0x37 ? 0x0106 : -0x0106)));
                    SetFlag(AuxiliaryFlag, true);
                    SetFlag(CarryFlag, true);
                }
                else
                {
                    SetFlag(AuxiliaryFlag, false);
                    SetFlag(CarryFlag, false);
                }
                State.AL &= 0x0F;
                return true;
            }
            case 0x60:
            {
                var originalEsp = State.ESP;
                var originalSp = StackPointer;
                var bytes = wide >> 3;
                var stackMask = StackAddressMask;
                var stack = unchecked((originalSp - (uint)(8 * bytes)) & stackMask);
                if (!TryWriteStack(stack, State.EDI, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.ESI, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.EBP, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, originalEsp, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.EBX, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.EDX, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.ECX, wide)) return false;
                stack = unchecked((stack + (uint)bytes) & stackMask);
                if (!TryWriteStack(stack, State.EAX, wide)) return false;
                SetStackPointer(unchecked((originalSp - (uint)(8 * bytes)) & stackMask));
                return true;
            }
            case 0x61:
            {
                var originalSp = State.SP;
                uint espHigh = 0;
                // Rejestry zdjęte przed wyjątkiem (przekroczenie limitu stosu) zostają zatwierdzone, SP wraca (SingleStepTests/80386, wektor #681).
                var wideSize = wide;
                bool PopInto(int register)
                {
                    if (!TryPop(wideSize, out var value)) { State.SP = originalSp; return false; }
                    WriteRegister(register, wideSize, value);
                    return true;
                }
                if (!PopInto(7) || !PopInto(6) || !PopInto(5)) return false;
                if (!TryPop(wide, out var poppedEsp)) { State.SP = originalSp; return false; }
                if (wide == 32) espHigh = poppedEsp & 0xFFFF0000u;
                if (!PopInto(3) || !PopInto(2) || !PopInto(1) || !PopInto(0)) return false;
                if (wide == 32 && StackAddressMask != uint.MaxValue) State.ESP = espHigh | State.SP;
                return true;
            }
            case 0x62:
            {
                var operand = decoder.DecodeModRm();
                if (operand.IsRegister) return SetPendingFault(6, "BOUND wymaga operandu pamięciowego.");
                var wrapsBounds = WrapsRealModeFarPointer(decoder.AddressSize32, operand.Offset, wide);
                if (!wrapsBounds && !TryCheckedAddress(operand.Segment, operand.Offset, wide * 2, write: false, out _)) return false;
                var index = ReadRegister(operand.Reg, wide);
                uint lower, upper;
                if (wrapsBounds)
                {
                    lower = ReadWrappedPointer(operand, 0, wide);
                    upper = ReadWrappedPointer(operand, (uint)(wide >> 3), wide);
                }
                else
                {
                    if (!TryReadOperand(operand, wide, out lower)) return false;
                    if (!TryReadOperand(operand with { Offset = operand.Offset + (uint)(wide >> 3) }, wide, out upper)) return false;
                }
                if (Signed(index, wide) < Signed(lower, wide) || Signed(index, wide) > Signed(upper, wide))
                    return SetPendingFault(5, "Wynik BOUND poza zakresem.");
                return true;
            }
            case 0x63: ExecuteAdjustRpl(ref decoder); return true;
            case 0x68: return TryPush(decoder.ReadImmediate(), wide);
            case 0x6A: return TryPush(unchecked((uint)(sbyte)decoder.ReadByte()) & WidthMask(wide), wide);
            case 0x69 or 0x6B: ExecuteExtended(ref decoder); return true;
            default:
                return SetPendingFault(6, $"Nieznany lub zarezerwowany rozkaz 80386 {op:X4}.");
        }
    }

    private bool ExecuteAluOpcode(ref Cpu80386Decoder decoder, ushort opcode, int wide)
    {
        var operation = opcode >> 3;
        var width = (opcode & 1) == 0 ? 8 : wide;
        var form = opcode & 7;
        if (form >= 4)
        {
            var source = Immediate(ref decoder, width);
            var result = Alu(operation, ReadRegister(0, width), source, width);
            if (operation != 7) WriteRegister(0, width, result);
            return true;
        }
        var operand = decoder.DecodeModRm();
        if (!TryReadOperand(operand, width, out var memory)) return false;
        var register = ReadRegister(operand.Reg, width);
        var reverse = (opcode & 2) != 0;
        if (!reverse) return ExecuteAluToOperand(operand, width, operation, memory, register);
        var aluResult = Alu(operation, register, memory, width);
        if (operation != 7) WriteRegister(operand.Reg, width, aluResult);
        return true;
    }

    private bool ExecuteAluToOperand(Cpu80386RmOperand operand, int width, int operation, uint left, uint right)
    {
        var result = ComputeAluValue(operation, left, right, width, out var carry);
        if (operation != 7 && !TryWriteOperand(operand, width, result)) return false;
        CommitAluFlags(operation, left, right, result, width, carry);
        return true;
    }

    private bool TryExecuteEnter(ref Cpu80386Decoder decoder, int width)
    {
        var allocation = decoder.ReadWord(); var level = decoder.ReadByte() & 31;
        var originalSp = StackPointer;
        var frame = width == 32 ? State.EBP : State.BP;
        if (!TryPush(frame, width)) { SetStackPointer(originalSp); return false; }
        var framePointer = StackPointer;
        for (var i = 1; i < level; i++)
        {
            frame = unchecked((frame - (uint)(width >> 3)) & StackAddressMask);
            if (!TryReadStack(frame, width, out var frameVal) || !TryPush(frameVal, width))
            {
                SetStackPointer(originalSp);
                return false;
            }
        }
        if (level != 0 && !TryPush(framePointer, width)) { SetStackPointer(originalSp); return false; }
        if (width == 32) State.EBP = framePointer; else State.BP = (ushort)framePointer;
        SetStackPointer(unchecked((StackPointer - allocation) & StackAddressMask));
        if (!TryCheckedAddress(Cpu80386SegmentRegister.SS, StackPointer, 8, write: false, out _))
        {
            SetStackPointer(originalSp);
            return false;
        }
        return true;
    }

    private static bool WrapsRealModeFarPointer(bool addressSize32, uint offset, int width)
        => !addressSize32 && (ushort)offset == (width == 16 ? 0xFFFE : 0xFFFC);

    private uint ReadWrappedPointer(Cpu80386RmOperand operand, uint displacement, int width)
    {
        uint value = 0;
        for (var i = 0; i < width / 8; i++)
        {
            var offset = unchecked((ushort)(operand.Offset + displacement + (uint)i));
            value |= (uint)LinearBus.Read(CheckedAddress(operand.Segment, offset, 8)) << (8 * i);
        }
        return value;
    }

    // perf-reviewed 2026-12-30: non-overlapping REP MOVSD in flat dense RAM (64M dwords, Release, i5-10400F): 441.9/444.1 ms -> 9.4/10.6 ms; repeat medians 9.6–10.6 ms, 0 B, cycles unchanged.
    private bool ExecuteString(ref Cpu80386Decoder decoder, ushort opcode, int maxCycles)
    {
        var width = (opcode & 1) == 0 ? 8 : decoder.OperandSize32 ? 32 : 16;
        var bytes = width >> 3;
        var address32 = decoder.AddressSize32;
        uint count = address32 ? State.Gpr[1] : (ushort)State.Gpr[1];
        bool repeated = decoder.RepeatPrefix != Cpu80386RepeatPrefix.None;
        if (repeated && count == 0) return true;
        var sourceOffset = address32 ? State.Gpr[6] : (ushort)State.Gpr[6];
        var destinationOffset = address32 ? State.Gpr[7] : (ushort)State.Gpr[7];
        var sourceSegment = decoder.SegmentOverride == Cpu80386SegmentRegister.None ? Cpu80386SegmentRegister.DS : decoder.SegmentOverride;
        var step = (State.SystemEflags & 0x400) != 0 ? unchecked((uint)-bytes) : (uint)bytes;

        var isIoString = opcode is >= 0x6C and <= 0x6F;
        var maxIterations = repeated && maxCycles > 0 && !isIoString && (State.SystemEflags & 0x100) == 0
            ? Math.Max(1, maxCycles / 7)
            : 1;
        var conditional = opcode is 0xA6 or 0xA7 or 0xAE or 0xAF;
        var repe = decoder.RepeatPrefix == Cpu80386RepeatPrefix.Repe;
        var usesSource = opcode is 0x6E or 0x6F or 0xA4 or 0xA5 or 0xA6 or 0xA7 or 0xAC or 0xAD;
        var usesDest = opcode is 0x6C or 0x6D or 0xA4 or 0xA5 or 0xA6 or 0xA7 or 0xAA or 0xAB or 0xAE or 0xAF;
        var pagingEnabled = (int)State.CR0 < 0;
        var fastSource = false;
        uint sourceBase = 0;
        uint sourceMaxOffset = 0;
        var fastDest = false;
        uint destBase = 0;
        uint destMaxOffset = 0;
        if (maxIterations > 1)
        {
            if (usesSource)
            {
                ref readonly var sourceCache = ref State.SegmentCaches[(int)sourceSegment];
                if (sourceCache.Valid && (sourceCache.AccessRights & 0x1E) == 0x12 && sourceCache.Limit >= (uint)(bytes - 1))
                {
                    fastSource = true;
                    sourceBase = sourceCache.Base;
                    sourceMaxOffset = sourceCache.Limit - (uint)(bytes - 1);
                }
            }
            if (usesDest)
            {
                ref readonly var destCache = ref State.SegmentCaches[(int)Cpu80386SegmentRegister.ES];
                if (destCache.Valid && (destCache.AccessRights & 0x1E) == 0x12 && destCache.Limit >= (uint)(bytes - 1))
                {
                    fastDest = true;
                    destBase = destCache.Base;
                    destMaxOffset = destCache.Limit - (uint)(bytes - 1);
                }
            }
        }
        var iterations = 0;

        if (opcode == 0xA5 && fastSource && fastDest
            && TryExecuteRepMovsdDenseRam(ref decoder, count, sourceOffset, destinationOffset,
                sourceBase, sourceMaxOffset, destBase, destMaxOffset, maxIterations))
            return true;

        while (true)
        {
            uint source = 0, destination = 0;
            if (usesSource)
            {
                if (fastSource && sourceOffset <= sourceMaxOffset)
                {
                    source = ReadLinear(unchecked(sourceBase + sourceOffset), width);
                }
                else if (!TryReadStringMemory(sourceSegment, sourceOffset, width, out source))
                {
                    CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                    return false;
                }
            }
            if (opcode is 0xA6 or 0xA7 or 0xAE or 0xAF)
            {
                if (fastDest && destinationOffset <= destMaxOffset)
                {
                    destination = ReadLinear(unchecked(destBase + destinationOffset), width);
                }
                else if (!TryReadStringMemory(Cpu80386SegmentRegister.ES, destinationOffset, width, out destination))
                {
                    CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                    return false;
                }
            }
            switch (opcode)
            {
                case 0x6C: case 0x6D:
                    if (!TryInput(State.DX, width, out var ioVal) || !TryWriteStringMemory(destinationOffset, ioVal, width))
                    {
                        CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                        return false;
                    }
                    break;
                case 0x6E: case 0x6F:
                    if (!TryOutput(State.DX, width, source))
                    {
                        CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                        return false;
                    }
                    break;
                case 0xA4: case 0xA5:
                    if (fastDest && destinationOffset <= destMaxOffset)
                    {
                        WriteLinear(unchecked(destBase + destinationOffset), width, source);
                    }
                    else if (!TryWriteStringMemory(destinationOffset, source, width))
                    {
                        CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                        return false;
                    }
                    break;
                case 0xA6: case 0xA7:
                    Alu(7, source, destination, width);
                    break;
                case 0xAA: case 0xAB:
                {
                    var accumulator = ReadRegister(0, width);
                    if (fastDest && destinationOffset <= destMaxOffset)
                    {
                        WriteLinear(unchecked(destBase + destinationOffset), width, accumulator);
                    }
                    else if (!TryWriteStringMemory(destinationOffset, accumulator, width))
                    {
                        CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
                        return false;
                    }
                    break;
                }
                case 0xAC: case 0xAD:
                    WriteRegister(0, width, source);
                    break;
                case 0xAE: case 0xAF:
                    Alu(7, ReadRegister(0, width), destination, width);
                    break;
            }
            if (usesSource) sourceOffset = unchecked(sourceOffset + step);
            if (usesDest) destinationOffset = unchecked(destinationOffset + step);
            iterations++;
            if (!repeated) break;
            count = address32 ? unchecked(count - 1) : unchecked((ushort)(count - 1));
            if (pagingEnabled)
                CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, true, count);
            if (count == 0 || (conditional && (repe ? !State.GetZeroFlag() : State.GetZeroFlag())))
                break;
            if (iterations >= maxIterations)
            {
                IsInstructionSliceContinuation = true;
                State.EIP = decoder.StartEip;
                break;
            }
        }
        CommitStringState(usesSource, sourceOffset, usesDest, destinationOffset, address32, repeated, count);
        _extraCycles = (iterations - 1) * 7;
        return true;
    }

    private bool TryExecuteRepMovsdDenseRam(
        ref Cpu80386Decoder decoder,
        uint count,
        uint sourceOffset,
        uint destinationOffset,
        uint sourceBase,
        uint sourceMaxOffset,
        uint destBase,
        uint destMaxOffset,
        int maxIterations)
    {
        if (!decoder.AddressSize32 || !decoder.OperandSize32
            || decoder.RepeatPrefix == Cpu80386RepeatPrefix.None
            || maxIterations <= 1
            || (State.SystemEflags & 0x400u) != 0
            || (int)State.CR0 < 0
            || AlignmentCheckEnabled
            || _denseRam is not { } ram)
            return false;

        var iterationCount = (int)Math.Min(count, (uint)maxIterations);
        if (iterationCount <= 1) return false;

        var byteCount = (uint)((ulong)iterationCount * 4);
        var lastSourceOffset = (ulong)sourceOffset + (ulong)(iterationCount - 1) * 4;
        var lastDestinationOffset = (ulong)destinationOffset + (ulong)(iterationCount - 1) * 4;
        if (lastSourceOffset > sourceMaxOffset || lastDestinationOffset > destMaxOffset)
            return false;

        var sourceAddress = (ulong)sourceBase + sourceOffset;
        var destinationAddress = (ulong)destBase + destinationOffset;
        if (sourceAddress > uint.MaxValue || destinationAddress > uint.MaxValue
            || !IsDirectRam((uint)sourceAddress, byteCount)
            || !IsDirectRam((uint)destinationAddress, byteCount))
            return false;

        var sourceEnd = sourceAddress + byteCount;
        var destinationEnd = destinationAddress + byteCount;
        if (sourceAddress < destinationEnd && destinationAddress < sourceEnd)
            return false;

        Array.Copy(ram, (int)sourceAddress, ram, (int)destinationAddress, (int)byteCount);

        var bytesCopied = (uint)((ulong)iterationCount * 4);
        sourceOffset = unchecked(sourceOffset + bytesCopied);
        destinationOffset = unchecked(destinationOffset + bytesCopied);
        count -= (uint)iterationCount;
        CommitStringState(true, sourceOffset, true, destinationOffset, address32: true, repeated: true, count);
        if (count != 0)
        {
            IsInstructionSliceContinuation = true;
            State.EIP = decoder.StartEip;
        }
        _extraCycles = (iterationCount - 1) * 7;
        return true;
    }

    private void CommitStringState(
        bool usesSource,
        uint sourceOffset,
        bool usesDest,
        uint destinationOffset,
        bool address32,
        bool repeated,
        uint count)
    {
        if (usesSource) SetStringIndex(6, sourceOffset, address32);
        if (usesDest) SetStringIndex(7, destinationOffset, address32);
        if (repeated)
        {
            if (address32) State.Gpr[1] = count;
            else State.CX = (ushort)count;
        }
    }

    private bool TryReadStringMemory(Cpu80386SegmentRegister segment, uint offset, int width, out uint value)
    {
        if (!TryCheckedAddress(segment, offset, width, write: false, out var address))
        {
            value = 0;
            return false;
        }
        value = ReadLinear(address, width);
        return true;
    }

    private bool TryWriteStringMemory(uint offset, uint value, int width)
    {
        if (!TryCheckedAddress(Cpu80386SegmentRegister.ES, offset, width, write: true, out var address))
            return false;
        WriteLinear(address, width, value);
        return true;
    }

    private void SetStringIndex(int register, uint value, bool address32)
    {
        if (address32) State.Gpr[register] = value;
        else State.Gpr[register] = (State.Gpr[register] & 0xFFFF0000) | (ushort)value;
    }

    private void Push(uint value, int width)
    {
        var mask = StackAddressMask;
        var sp = unchecked((StackPointer - (uint)(width >> 3)) & mask);
        WriteStack(sp, value, width); SetStackPointer(sp);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryPush(uint value, int width)
    {
        var is32 = (State.CR0 & 1u) != 0 && State.SsCache.Default32Bit;
        var mask = is32 ? uint.MaxValue : 0xFFFFu;
        var esp = State.Gpr[4];
        var sp = unchecked(((is32 ? esp : (ushort)esp) - (uint)(width >> 3)) & mask);
        if (!TryWriteStack(sp, value, width)) return false;
        State.Gpr[4] = is32 ? sp : (esp & 0xFFFF0000u) | (ushort)sp;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryPop(int width, out uint value)
    {
        var is32 = (State.CR0 & 1u) != 0 && State.SsCache.Default32Bit;
        var mask = is32 ? uint.MaxValue : 0xFFFFu;
        var esp = State.Gpr[4];
        var sp = is32 ? esp : (ushort)esp;
        if (!TryReadStack(sp, width, out value)) return false;
        var nextSp = unchecked((sp + (uint)(width >> 3)) & mask);
        State.Gpr[4] = is32 ? nextSp : (esp & 0xFFFF0000u) | (ushort)nextSp;
        return true;
    }

    private uint PopSegment(int width)
    {
        var stackMask = StackAddressMask;
        var sp = StackPointer;
        var value = ReadStack(sp, 16);
        SetStackPointer(unchecked((sp + (uint)(width >> 3)) & stackMask));
        return value;
    }

    private bool TryPopSegment(int width, out uint value)
    {
        var stackMask = StackAddressMask;
        var sp = StackPointer;
        if (!TryReadStack(sp, 16, out value)) return false;
        SetStackPointer(unchecked((sp + (uint)(width >> 3)) & stackMask));
        return true;
    }

    private uint ReadStack(uint sp, int width) => ReadLinear(CheckedAddress(Cpu80386SegmentRegister.SS, sp, width), width);

    private void WriteStack(uint sp, uint value, int width) => WriteLinear(CheckedAddress(Cpu80386SegmentRegister.SS, sp, width, write: true), width, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadStack(uint sp, int width, out uint value)
    {
        if (!TryCheckedAddress(Cpu80386SegmentRegister.SS, sp, width, write: false, out var address))
        {
            value = 0;
            return false;
        }
        value = ReadLinear(address, width);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteStack(uint sp, uint value, int width)
    {
        if (!TryCheckedAddress(Cpu80386SegmentRegister.SS, sp, width, write: true, out var address))
            return false;
        WriteLinear(address, width, value);
        return true;
    }

    // PRM 9.5/9.8 and 14.3: real-mode faults push FLAGS, CS and the faulting IP, not the next IP.
    // All IVT/stack checks precede writes. Faults during delivery require the I302 #DF/shutdown pipeline.
    private void DeliverRealModeFault(byte vector)
    {
        var entry = (uint)vector * 4;
        if (entry + 3 > State.IdtrLimit) throw new NotSupportedException("Wektor poza IDTR; zagnieżdżone wyjątki wymagają I302.");
        var stack = State.SP;
        for (var i = 0; i < 3; i++)
        {
            stack = unchecked((ushort)(stack - 2));
            CheckedAddress(Cpu80386SegmentRegister.SS, stack, 16);
        }
        var address = unchecked(State.IdtrBase + entry);
        var ip = LinearBus.ReadWord(address);
        var cs = LinearBus.ReadWord(unchecked(address + 2));
        PushFaultWord(State.Flags);
        PushFaultWord(State.CS);
        PushFaultWord(State.IP);
        State.ClearSystemFlags(0x00010300u); // Interrupt entry clears TF, IF and RF.
        LoadRealSegment(1, cs);
        State.EIP = ip;
        State.Halted = false;
    }

    private void PushFaultWord(ushort value)
    {
        var stack = unchecked((ushort)(State.SP - 2));
        WriteOperand(new(0, false, 0, Cpu80386SegmentRegister.SS, stack), 16, value);
        State.SP = stack;
    }
}
