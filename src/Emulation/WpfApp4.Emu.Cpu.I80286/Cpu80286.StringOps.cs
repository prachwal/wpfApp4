using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>String instructions and REP handling.</summary>
public sealed partial class Cpu80286
{
    // --- string instructions + REP/REPE/REPNE — see docs/emulation/archive/tasks/E24-cpu-80286.md ---

    private void RegisterStringOps()
    {
        // Costs use the Intel 80286 manual's separate non-REP and REP iteration rates.
        // Delegaty bajt/słowo tworzone raz tutaj: lambda w czasie wykonania (() => Movs(...)) alokowała domknięcie przy każdej instrukcji łańcuchowej.
        var movs = new Action[] { () => Movs(false), () => Movs(true) };
        var cmps = new Action[] { () => Cmps(false), () => Cmps(true) };
        var stos = new Action[] { () => Stos(false), () => Stos(true) };
        var lods = new Action[] { () => Lods(false), () => Lods(true) };
        var scas = new Action[] { () => Scas(false), () => Scas(true) };
        Opcodes.Register(0xFE, (byte)0xA4, opcode => ExecuteStringOp(5, 5, 4, movs[opcode & 1], conditional: false, destinationFaultCountDelta: -1, repMovsOpcode: opcode));
        Opcodes.Register(0xFE, (byte)0xA6, opcode => ExecuteStringOp(8, 5, 9, cmps[opcode & 1], conditional: true, destinationFaultCountDelta: 1));
        Opcodes.Register(0xFE, (byte)0xAA, opcode => ExecuteStringOp(3, 4, 3, stos[opcode & 1], conditional: false, destinationFaultCountDelta: -1));
        Opcodes.Register(0xFE, (byte)0xAC, opcode => ExecuteStringOp(5, 9, 13, lods[opcode & 1], conditional: false));
        Opcodes.Register(0xFE, (byte)0xAE, opcode => ExecuteStringOp(7, 5, 8, scas[opcode & 1], conditional: true));
    }

    /// <summary>REP/REPE/REPZ repeats unconditionally for MOVS/STOS/LODS (conditional=false, the
    /// ZF check below never applies) and while-equal/while-not-equal for CMPS/SCAS
    /// (conditional=true) — same shape as CpuVibe.Z80's LDIR/CPIR repeat wrappers. Cost: a single
    /// non-prefixed instance costs exactly <paramref name="perIterationCost"/>; a REP-prefixed run
    /// of N&gt;0 iterations costs the documented prefix setup plus N × the instruction's iteration
    /// rate. The fixed setup cost is charged even when CX is already 0.</summary>
    internal void ExecuteStringOp(int singleCost, int repeatSetupCost, int perIterationCost, Action op, bool conditional,
        int destinationFaultCountDelta = 0, byte? repMovsOpcode = null)
    {
        if (_exactTimingEnabled && !conditional && _repPrefix != RepPrefix.None &&
            !_repContinuation && _state.CX != 0)
            AdvancePrefetchCycles(repMovsOpcode.HasValue ? repeatSetupCost : 6);
        if (_exactTimingEnabled && conditional && !_repContinuation &&
            (_repPrefix == RepPrefix.None || _state.CX != 0))
            AdvancePrefetchCycles(_repPrefix == RepPrefix.None ? 6 : 13);

        if (_repPrefix == RepPrefix.None)
        {
            _repContinuation = false;
            op();
            _extraCyclesThisStep += singleCost;
            return;
        }

        var continuing = _repContinuation;
        var interruptShadowForInstruction = _interruptShadowForCurrentStep;
        _repContinuation = false;
        int iterations = 0;
        while (_state.CX != 0)
        {
            // The 80286 microcode decrements CX at the start of each attempt, so a fault leaves CX
            // already decremented for the interrupted element. The destination-access fault paths
            // then adjust it further: MOVS/STOS lose one more count, CMPS restores the decrement
            // (hardware-captured REP vectors).
            _state.CX--;
            _stringDestinationFault = false;
            try
            {
                op();
            }
            catch (FaultAbortException)
            {
                if (_stringDestinationFault) _state.CX = (ushort)(_state.CX + destinationFaultCountDelta);
                throw;
            }
            iterations++;
            bool repeat = _state.CX != 0;
            if (conditional)
            {
                if (_repPrefix == RepPrefix.F3 && !_state.ZF) repeat = false; // REPE/REPZ
                if (_repPrefix == RepPrefix.F2 && _state.ZF) repeat = false; // REPNE/REPNZ
            }
            if (!repeat) break;

            // REP is interruptible between primitives, so the first primitive consumes the STI/SS shadow.
            interruptShadowForInstruction = false;
            bool interruptPending = _state.PendingNmi ||
                (_state.PendingMaskableInterrupt && _state.IF && !interruptShadowForInstruction);
            bool singleStepPending = _state.TF;
            if (interruptPending || singleStepPending)
            {
                // REP MOVS restarts with all prefixes after an external interrupt on 80286.
                _state.IP = repMovsOpcode.HasValue ? _instructionStartIp : _lastPrefixIp;
                break;
            }

            if (_sliceRepeatingString)
            {
                _repInstructionStartIp = _instructionStartIp;
                _repInterruptReturnIp = repMovsOpcode.HasValue ? _instructionStartIp : _lastPrefixIp;
                _repDecodedOpcode = null;
                if (_exactTimingEnabled && repMovsOpcode is { } opcode)
                {
                    _repDecodedOpcode = opcode;
                    _repNextIp = _state.IP;
                }
                _state.IP = _repInstructionStartIp;
                _repContinuation = true;
                break;
            }
        }

        _extraCyclesThisStep += (continuing ? 0 : repeatSetupCost) + iterations * perIterationCost;
        if (_exactTimingEnabled && iterations != 0 && !repMovsOpcode.HasValue)
        {
            _extraCyclesThisStep++;
            if (conditional && _state.CX == 0 &&
                (_repPrefix == RepPrefix.F3 ? _state.ZF : !_state.ZF))
                _extraCyclesThisStep++;
        }
    }

    private void Movs(bool word)
    {
        ushort srcSeg = _segmentOverride ?? _state.DS;
        var srcRole = _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister;
        ushort sourceIndex = _state.SI;
        ushort destinationIndex = _state.DI;
        int delta = word ? 2 : 1;
        if (_state.DF) delta = -delta;
        // 80286 order: the source pointer is advanced before the source read, the destination
        // pointer before the destination write — a source fault therefore leaves SI updated and DI
        // not, while a destination fault leaves both updated (hardware-captured vectors).
        _state.SI = (ushort)(_state.SI + delta);
        if (_exactTimingEnabled && _repPrefix == RepPrefix.None)
            AdvancePrefetchCycles(_instructionHadPrefix ? 6 : 5);
        if (word)
        {
            var value = ReadMem16(srcSeg, sourceIndex, srcRole);
            if (_exactTimingEnabled && _repPrefix == RepPrefix.None) AdvanceExactIdleCycles(3);
            _state.DI = (ushort)(_state.DI + delta);
            _stringDestinationFault = true;
            WriteMem16(_state.ES, destinationIndex, value, segmentRegister: Cpu80286SegmentRegister.ES);
            _stringDestinationFault = false;
        }
        else
        {
            var value = ReadMem8(srcSeg, sourceIndex, segmentRegister: srcRole);
            if (_exactTimingEnabled && _repPrefix == RepPrefix.None) AdvanceExactIdleCycles(3);
            _state.DI = (ushort)(_state.DI + delta);
            _stringDestinationFault = true;
            WriteMem8(_state.ES, destinationIndex, value, segmentRegister: Cpu80286SegmentRegister.ES);
            _stringDestinationFault = false;
        }
        if (_exactTimingEnabled && _repPrefix == RepPrefix.None)
            AdvanceExactIdleCycles(2);
    }

    private void Cmps(bool word)
    {
        ushort srcSeg = _segmentOverride ?? _state.DS;
        var srcRole = _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister;
        ushort sourceIndex = _state.SI;
        ushort destinationIndex = _state.DI;
        int delta = word ? 2 : 1;
        if (_state.DF) delta = -delta;
        // 80286 CMPS order: destination pointer advanced and ES:DI read first, then the source side.
        _state.DI = (ushort)(_state.DI + delta);
        _stringDestinationFault = true;
        if (word)
        {
            ushort b = ReadMem16(_state.ES, destinationIndex, Cpu80286SegmentRegister.ES);
            _stringDestinationFault = false;
            if (_exactTimingEnabled) AdvanceExactIdleCycles(4);
            _state.SI = (ushort)(_state.SI + delta);
            ushort a = ReadMem16(srcSeg, sourceIndex, srcRole);
            SetSubFlags(a, b, 0, a - b, true);
        }
        else
        {
            byte b = ReadMem8(_state.ES, destinationIndex, segmentRegister: Cpu80286SegmentRegister.ES);
            _stringDestinationFault = false;
            if (_exactTimingEnabled) AdvanceExactIdleCycles(4);
            _state.SI = (ushort)(_state.SI + delta);
            byte a = ReadMem8(srcSeg, sourceIndex, segmentRegister: srcRole);
            SetSubFlags(a, b, 0, a - b, false);
        }

        var repeats = _state.CX > 1 &&
            (_repPrefix != RepPrefix.F3 || _state.ZF) &&
            (_repPrefix != RepPrefix.F2 || !_state.ZF);
        if (_exactTimingEnabled && _repPrefix != RepPrefix.None && repeats)
            AdvanceExactIdleCycles(10);

    }

    private void Scas(bool word)
    {
        ushort destinationIndex = _state.DI;
        int delta = word ? 2 : 1;
        if (_state.DF) delta = -delta;
        _state.DI = (ushort)(_state.DI + delta);
        if (word)
        {
            ushort b = ReadMem16(_state.ES, destinationIndex, Cpu80286SegmentRegister.ES);
            SetSubFlags(_state.AX, b, 0, _state.AX - b, true);
        }
        else
        {
            byte b = ReadMem8(_state.ES, destinationIndex, segmentRegister: Cpu80286SegmentRegister.ES);
            SetSubFlags(_state.AL, b, 0, _state.AL - b, false);
        }

    }

    private void Lods(bool word)
    {
        ushort srcSeg = _segmentOverride ?? _state.DS;
        var srcRole = _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister;
        ushort sourceIndex = _state.SI;
        int delta = word ? 2 : 1;
        _state.SI = (ushort)(_state.SI + (_state.DF ? -delta : delta));
        if (word) _state.AX = ReadMem16(srcSeg, sourceIndex, srcRole);
        else _state.AL = ReadMem8(srcSeg, sourceIndex, segmentRegister: srcRole);
    }

    private void Stos(bool word)
    {
        ushort destinationIndex = _state.DI;
        int delta = word ? 2 : 1;
        _state.DI = (ushort)(_state.DI + (_state.DF ? -delta : delta));
        if (_exactTimingEnabled)
            AdvancePrefetchCycles(_repPrefix != RepPrefix.None ? 6 : _instructionHadPrefix ? 6 : 5);
        _stringDestinationFault = true;
        if (word) WriteMem16(_state.ES, destinationIndex, _state.AX, segmentRegister: Cpu80286SegmentRegister.ES);
        else WriteMem8(_state.ES, destinationIndex, _state.AL, segmentRegister: Cpu80286SegmentRegister.ES);
        if (_exactTimingEnabled)
            AdvanceExactIdleCycles(_repPrefix == RepPrefix.None ? 2 : _state.CX <= 1 ? 3 : 0);
    }
}
