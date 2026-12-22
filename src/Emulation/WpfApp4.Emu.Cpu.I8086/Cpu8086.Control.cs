using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>Control transfer, processor control and ESC.</summary>
public sealed partial class Cpu8086
{
    // --- control transfer: JMP/CALL/RET (near+far), Jcc, LOOP family, INT/INTO/IRET ---

    private void RegisterControlTransfer()
    {
        Opcodes.Register(0xFF, (byte)0xE9, opcode =>
        {
            if (_exactTimingEnabled && _is8088)
            {
                FinishTakenRelativeBranch((short)ReadImmediate16());
                return;
            }
            short rel = (short)ReadImm16(); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue();
        }); // JMP near
        Opcodes.Register(0xFF, (byte)0xEB, opcode =>
        {
            if (_exactTimingEnabled && _is8088) { JumpShortExact(); return; }
            sbyte rel = (sbyte)ReadImm8(); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue();
        }); // JMP short
        Opcodes.Register(0xFF, (byte)0xEA, opcode => { ushort off = ReadImm16(); ushort seg = ReadImm16(); _state.IP = off; _state.CS = seg; FlushPrefetchQueue(); }); // JMP far (Ap)

        // Jcc — mask=0xE0 covers both the documented 0x70-0x7F block and the undocumented 0x60-0x6F
        // alias (real hardware doesn't distinguish bit 4 here) in a single registration. Base cost
        // (BaseCycles, registered below) is the not-taken 4; +12 if taken (16 total).
        Opcodes.Register(0xE0, (byte)0x60, opcode =>
        {
            if (_exactTimingEnabled && _is8088)
            {
                sbyte displacement = (sbyte)ReadImmediate8();
                if (EvalCond(opcode & 0xF)) FinishTakenRelativeBranch(displacement);
                else
                {
                    AdvancePrefetchCycles(2);
                    // An empty queue needs the in-flight fetch to finish before the next opcode handoff.
                    if (_prefetchCount == 0) AdvancePrefetchCycles(2);
                    _exactStepCyclesFollowTrace = true;
                }
                return;
            }
            sbyte rel = (sbyte)ReadImm8();
            if (EvalCond(opcode & 0xF)) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 12; }
        });

        Opcodes.Register(0xFF, (byte)0xE8, opcode => { short rel = (short)ReadImm16(); Push16(_state.IP); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); }); // CALL near
        Opcodes.Register(0xFF, (byte)0x9A, opcode => // CALL far (Ap)
        {
            ushort newIp = ReadImm16();
            ushort newCs = ReadImm16();
            Push16(_state.CS);
            Push16(_state.IP);
            _state.IP = newIp;
            _state.CS = newCs;
            FlushPrefetchQueue();
        });

        // RET/RETF — mask=0xFD wildcards bit 1, so each registration covers both the documented
        // opcode and its undocumented alias one bit off (0xC0↔0xC2, 0xC1↔0xC3, 0xC8↔0xCA, 0xC9↔0xCB).
        Opcodes.Register(0xFD, (byte)0xC0, opcode => { ushort imm = ReadImm16(); _state.IP = Pop16(); _state.SP = (ushort)(_state.SP + imm); FlushPrefetchQueue(); }); // RET Iw
        Opcodes.Register(0xFD, (byte)0xC1, opcode => { _state.IP = Pop16(); FlushPrefetchQueue(); }); // RET
        Opcodes.Register(0xFD, (byte)0xC8, opcode => { ushort imm = ReadImm16(); _state.IP = Pop16(); _state.CS = Pop16(); _state.SP = (ushort)(_state.SP + imm); FlushPrefetchQueue(); }); // RETF Iw
        Opcodes.Register(0xFD, (byte)0xC9, opcode => { _state.IP = Pop16(); _state.CS = Pop16(); FlushPrefetchQueue(); }); // RETF

        // LOOP-family not-taken bases and taken-path deltas follow Intel 8086 table 2-21.
        Opcodes.Register(0xFF, (byte)0xE0, opcode => ConditionalLoop(whileZero: false)); // LOOPNZ/LOOPNE
        Opcodes.Register(0xFF, (byte)0xE1, opcode => ConditionalLoop(whileZero: true)); // LOOPZ/LOOPE
        Opcodes.Register(0xFF, (byte)0xE2, opcode => // LOOP
        {
            if (_exactTimingEnabled && _is8088 && _state.CX != 1)
            {
                sbyte displacement = (sbyte)ReadImmediate8();
                _state.CX--;
                // LOOP decrements and tests CX before the relative branch microcode.
                AdvancePrefetchCycles(2);
                FinishTakenRelativeBranch(displacement);
                return;
            }
            sbyte rel = (sbyte)ReadImm8(); _state.CX--;
            if (_state.CX != 0) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 12; }
        });
        Opcodes.Register(0xFF, (byte)0xE3, opcode => // JCXZ: 6/18
        {
            if (_exactTimingEnabled && _is8088 && _state.CX != 0)
            {
                _ = ReadImmediate8();
                AdvancePrefetchCycles(4);
                _exactStepCyclesFollowTrace = true;
                return;
            }
            sbyte rel = (sbyte)ReadImm8();
            if (_state.CX == 0) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 12; }
        });

        Opcodes.Register(0xFF, (byte)0xCC, opcode => ServiceInterrupt(3)); // INT 3
        Opcodes.Register(0xFF, (byte)0xCD, opcode => ServiceInterrupt(ReadImm8())); // INT Ib
        Opcodes.Register(0xFF, (byte)0xCE, opcode =>
        {
            if (!_state.OF) return;
            ServiceInterrupt(4);
            _extraCyclesThisStep += 49; // 53 taken, 4 not taken
        }); // INTO
        Opcodes.Register(0xFF, (byte)0xCF, opcode => { _state.IP = Pop16(); _state.CS = Pop16(); _state.Flags = Pop16(); _suppressSingleStep = true; FlushPrefetchQueue(); }); // IRET
    }

    // perf-reviewed 2026-12-22: ADD/JMP 8088 Release 89.91 -> 91.00 ms exact, 0 B (best of five).
    private void JumpShortExact()
    {
        sbyte rel = (sbyte)ReadImmediate8();
        FinishTakenRelativeBranch(rel);
    }

    private void ConditionalLoop(bool whileZero)
    {
        if (_exactTimingEnabled && _is8088)
        {
            // Counter/condition work can overlap a displacement fetch on an empty queue.
            bool displacementQueued = _prefetchCount != 0;
            sbyte displacement = (sbyte)ReadImmediate8();
            _state.CX--;
            if (_state.CX != 0 && _state.ZF == whileZero)
            {
                AdvancePrefetchCycles(displacementQueued ? 4 : 2);
                FinishTakenRelativeBranch(displacement);
            }
            else
            {
                AdvancePrefetchCycles(4);
                _exactStepCyclesFollowTrace = true;
            }
            return;
        }

        sbyte rel = (sbyte)ReadImm8();
        _state.CX--;
        if (_state.CX != 0 && _state.ZF == whileZero)
        {
            _state.IP = (ushort)(_state.IP + rel);
            FlushPrefetchQueue();
            _extraCyclesThisStep += whileZero ? 12 : 14;
        }
    }

    // perf-reviewed 2026-12-22: CMP/JZ Release 39.59→38.23 ms fast, 65.43→74.32 ms exact, 0 B.
    // Exact mode records the outstanding sequential fetch and the restarted target fetch.
    private void FinishTakenRelativeBranch(int rel)
    {
        ushort target = (ushort)(_state.IP + rel);

        // The sequential fetch already in preparation completes before FLUSH.
        // The branch microcode then leaves three idle clocks before restarting the BIU.
        if (_prefetchTransferPhase != 0 || _busPreparationOwner == BusOwner.Prefetch)
        {
            while (_prefetchTransferPhase == 0) AdvancePrefetchCycles(1);
            AdvancePrefetchCycles(4 - _prefetchTransferPhase);
            if (_busPreparationOwner == BusOwner.Prefetch) ClearBusPreparation();
        }
        for (int i = 0; i < 3; i++) RecordIdleTState();
        _state.IP = target;
        FlushPrefetchQueue();
        // TR/TS/T0, target T1–T4, then the next fetch starts at the boundary.
        AdvancePrefetchCycles(8);
        _exactStepCyclesFollowTrace = true;
    }

    // --- processor control ---

    private void RegisterProcessorControl()
    {
        Opcodes.Register(0xFF, (byte)0xF4, opcode => _state.Halted = true); // HLT
        Opcodes.Register(0xFF, (byte)0xF5, opcode => _state.CF = !_state.CF); // CMC
        Opcodes.Register(0xFF, (byte)0xF8, opcode => _state.CF = false); // CLC
        Opcodes.Register(0xFF, (byte)0xF9, opcode => _state.CF = true); // STC
        Opcodes.Register(0xFF, (byte)0xFA, opcode => _state.IF = false); // CLI
        Opcodes.Register(0xFF, (byte)0xFB, opcode => { _state.IF = true; _maskableInterruptShadow = true; }); // STI
        Opcodes.Register(0xFF, (byte)0xFC, opcode => _state.DF = false); // CLD
        Opcodes.Register(0xFF, (byte)0xFD, opcode => _state.DF = true); // STD
        Opcodes.Register(0xFF, (byte)0xD4, opcode => Aam(ReadImm8())); // AAM
        Opcodes.Register(0xFF, (byte)0xD5, opcode => Aad(ReadImm8())); // AAD
    }

    // --- ESC (0xD8-0xDF): 8087 coprocessor interface — see docs/intel-8087/02-esc-interface.md.
    // Decodes the ModR/M byte (reusing the same DecodeRm every other ModR/M instruction uses) and
    // delegates to the injected coprocessor; a null coprocessor makes this a genuine no-op
    // (matching real hardware with no 8087 attached), replacing the NotSupportedException these
    // opcodes threw before this existed (they were simply unregistered).

    private void RegisterCoprocessorEsc()
    {
        for (byte esc = 0xD8; esc <= 0xDF; esc++)
        {
            byte escCaptured = esc;
            Opcodes.Register(0xFF, escCaptured, opcode =>
            {
                byte modrm = ReadModRm8();
                var rm = DecodeRm(modrm); // must run regardless of coprocessor presence — a
                                          // memory-operand ModR/M consumes displacement bytes
                                          // from the instruction stream (real hardware performs
                                          // that bus cycle even with no 8087 attached), skipping
                                          // it would desync IP from the next instruction
                if (_coprocessor is not null)
                {
                    _extraCyclesThisStep += _coprocessor.DrainBusyCycles(); // poprzednia instrukcja 8087 musi się skończyć, zanim przyjdzie następna
                    try { _coprocessor.Execute(escCaptured, modrm, rm); }
                    catch (NotSupportedException) { } // undefined 8087 encoding (e.g. 287/387 opcodes): ignored like an unknown ESC
                    _extraCyclesThisStep += rm.IsMemory ? 8 : 2; // the 8087 runs concurrently; only the host's bus/decode cost is charged here
                }
                else if (rm.IsMemory)
                {
                    _ = ReadMem16(rm.Segment, rm.Offset); // CPU fetches and discards the memory operand
                    _extraCyclesThisStep += 8; // Intel manual: ESC memory is 8 + EA clocks
                }
                else
                {
                    _extraCyclesThisStep += 2; // Intel manual: ESC register is 2 clocks
                }
            });
        }
    }
}
