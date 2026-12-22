using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>String instructions and REP handling.</summary>
public sealed partial class Cpu8086
{
    // --- string instructions + REP/REPE/REPNE — see docs/emulation/archive/tasks/E24-cpu-8086.md ---

    // perf-reviewed 2026-12-22: Release LODSW/JMP, 250k steps, median of three best-of-5 runs:
    // fast 30.31→31.00 ms, exact 69.15→79.13 ms; 4–12 MB→0 B by caching LODS delegates.
    private void RegisterStringOps()
    {
        // Costs use the Intel 8086 manual's separate non-REP and REP iteration rates.
        Opcodes.Register(0xFE, (byte)0xA4, opcode => ExecuteStringOp(18, 17, () => Movs((opcode & 1) != 0), conditional: false));
        Opcodes.Register(0xFE, (byte)0xA6, opcode => ExecuteStringOp(22, 22, () => Cmps((opcode & 1) != 0), conditional: true));
        Opcodes.Register(0xFE, (byte)0xAA, opcode => ExecuteStringOp(11, 10, () => Stos((opcode & 1) != 0), conditional: false));
        Action lodsb = () => Lods(false);
        Action lodsw = () => Lods(true);
        Opcodes.Register(0xFF, (byte)0xAC, opcode => ExecuteStringOp(12, 13, lodsb, conditional: false));
        Opcodes.Register(0xFF, (byte)0xAD, opcode => ExecuteStringOp(12, 13, lodsw, conditional: false));
        Opcodes.Register(0xFE, (byte)0xAE, opcode => ExecuteStringOp(15, 15, () => Scas((opcode & 1) != 0), conditional: true));
    }

    /// <summary>REP/REPE/REPZ repeats unconditionally for MOVS/STOS/LODS (conditional=false, the
    /// ZF check below never applies) and while-equal/while-not-equal for CMPS/SCAS
    /// (conditional=true) — same shape as CpuVibe.Z80's LDIR/CPIR repeat wrappers. Cost: a single
    /// non-prefixed instance costs exactly <paramref name="perIterationCost"/>; a REP-prefixed run
    /// of N&gt;0 iterations costs a one-time 9-cycle prefix-setup overhead plus N × that rate (the
    /// documented "9+rate×n" family of formulas). The fixed setup cost is charged even when CX is
    /// already 0, so the repeated string instruction performs no iterations but still costs 9 cycles.</summary>
    internal void ExecuteStringOp(int singleCost, int perIterationCost, Action op, bool conditional)
    {
        if (_exactTimingEnabled && !conditional && _repPrefix != RepPrefix.None &&
            !_repContinuation && _state.CX != 0)
            AdvancePrefetchCycles(6);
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
            op();
            iterations++;
            _state.CX--;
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
                // The 8086 samples interrupts and single-step traps between REP elements. It
                // remembers only the last prefix byte, so an interrupt return resumes there
                // (including the documented multi-prefix restart quirk).
                _state.IP = _lastPrefixIp;
                break;
            }

            if (_sliceRepeatingString)
            {
                _repInstructionStartIp = _instructionStartIp;
                _repInterruptReturnIp = _lastPrefixIp;
                _state.IP = _repInstructionStartIp;
                _repContinuation = true;
                break;
            }
        }

        _extraCyclesThisStep += (continuing ? 0 : 9) + iterations * perIterationCost;
        if (_exactTimingEnabled && iterations != 0)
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
        if (_exactTimingEnabled) AdvancePrefetchCycles(_repPrefix != RepPrefix.None || _instructionHadPrefix ? 6 : 5);
        if (word)
        {
            var value = ReadMem16(srcSeg, _state.SI);
            if (_exactTimingEnabled) AdvanceExactIdleCycles(3);
            WriteMem16(_state.ES, _state.DI, value);
        }
        else
        {
            var value = ReadMem8(srcSeg, _state.SI);
            if (_exactTimingEnabled) AdvanceExactIdleCycles(3);
            WriteMem8(_state.ES, _state.DI, value);
        }
        if (_exactTimingEnabled)
            AdvanceExactIdleCycles(_repPrefix == RepPrefix.None ? 2 : _state.CX <= 1 ? 3 : 0);
        int delta = word ? 2 : 1;
        _state.SI = (ushort)(_state.SI + (_state.DF ? -delta : delta));
        _state.DI = (ushort)(_state.DI + (_state.DF ? -delta : delta));
    }

    private void Cmps(bool word)
    {
        ushort srcSeg = _segmentOverride ?? _state.DS;
        if (word)
        {
            ushort a = ReadMem16(srcSeg, _state.SI);
            if (_exactTimingEnabled) AdvanceExactIdleCycles(4);
            ushort b = ReadMem16(_state.ES, _state.DI);
            SetSubFlags(a, b, 0, a - b, true);
        }
        else
        {
            byte a = ReadMem8(srcSeg, _state.SI);
            if (_exactTimingEnabled) AdvanceExactIdleCycles(4);
            byte b = ReadMem8(_state.ES, _state.DI);
            SetSubFlags(a, b, 0, a - b, false);
        }

        var repeats = _state.CX > 1 &&
            (_repPrefix != RepPrefix.F3 || _state.ZF) &&
            (_repPrefix != RepPrefix.F2 || !_state.ZF);
        if (_exactTimingEnabled && _repPrefix != RepPrefix.None && repeats)
            AdvanceExactIdleCycles(10);

        int delta = word ? 2 : 1;
        _state.SI = (ushort)(_state.SI + (_state.DF ? -delta : delta));
        _state.DI = (ushort)(_state.DI + (_state.DF ? -delta : delta));
    }

    private void Scas(bool word)
    {
        if (word)
        {
            ushort b = ReadMem16(_state.ES, _state.DI);
            SetSubFlags(_state.AX, b, 0, _state.AX - b, true);
        }
        else
        {
            byte b = ReadMem8(_state.ES, _state.DI);
            SetSubFlags(_state.AL, b, 0, _state.AL - b, false);
        }

        int delta = word ? 2 : 1;
        _state.DI = (ushort)(_state.DI + (_state.DF ? -delta : delta));
    }

    // perf-reviewed 2026-12-22: LODSW/JMP exact 69.15→79.13 ms, 4–12 MB→0 B;
    // the source read now waits for the EU bus handoff.
    private void Lods(bool word)
    {
        ushort srcSeg = _segmentOverride ?? _state.DS;
        // MOVS/LODS microcode puts the index on IND before requesting the read.
        if (_exactTimingEnabled && _repPrefix == RepPrefix.None) _euBusRequestTState = _stepTraceTState + 2;
        if (word) _state.AX = ReadMem16(srcSeg, _state.SI);
        else _state.AL = ReadMem8(srcSeg, _state.SI);
        int delta = word ? 2 : 1;
        _state.SI = (ushort)(_state.SI + (_state.DF ? -delta : delta));
    }

    private void Stos(bool word)
    {
        if (_exactTimingEnabled)
            AdvancePrefetchCycles(_repPrefix != RepPrefix.None ? 6 : _instructionHadPrefix ? 6 : 5);
        if (word) WriteMem16(_state.ES, _state.DI, _state.AX);
        else WriteMem8(_state.ES, _state.DI, _state.AL);
        if (_exactTimingEnabled)
            AdvanceExactIdleCycles(_repPrefix == RepPrefix.None ? 2 : _state.CX <= 1 ? 3 : 0);
        int delta = word ? 2 : 1;
        _state.DI = (ushort)(_state.DI + (_state.DF ? -delta : delta));
    }
}
