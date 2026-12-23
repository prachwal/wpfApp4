using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>Opcode registration: ALU family, data transfer, GRP1-GRP5.</summary>
public sealed partial class Cpu8086
{
    // --- ADD/OR/ADC/SBB/AND/SUB/XOR/CMP base-opcode-space family (0x00-0x3F) + the per-ALU-op
    // "special" slots (segment PUSH/POP, BCD adjusts) that share the same 8-opcode-per-op shape ---

    // perf-reviewed 2026-12-22: Release direct ADD/JMP, 250k steps, median of three best-of-5 runs:
    // fast 47.59→47.91 ms, exact 119.50→124.54 ms, 0 B; exact now schedules all ALU reads.
    private void RegisterAluFamily()
    {
        // Eb,Gb (d=0,w=0) — mask=0xC7 leaves bits 5-3 (the ALU op) and bits 7-6=00 free/fixed.
        // Cost: a memory r/m destination pays 16+EA, except CMP which does not write and costs
        // 9+EA. Register-to-register is a flat 3 either direction. Resolved here, not via BaseCycles,
        // since register-vs-memory only becomes known after decoding ModR/M's mod field.
        Opcodes.Register(0xC7, 0x00, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
            int reg = (modrm >> 3) & 7;
            byte result = ComputeAlu8(aluOp, ReadRm8(rm), GetReg8(reg));
            if (aluOp != 7)
            {
                // SST 8088 v2: the EU executes between the memory read and write.
                if (_exactTimingEnabled && rm.IsMemory) AdvancePrefetchCycles(7);
                WriteRm8(rm, result, deferT4: _exactTimingEnabled && rm.IsMemory);
                if (_exactTimingEnabled && rm.IsMemory) _exactStepCyclesFollowTrace = true;
            }
            _extraCyclesThisStep += rm.IsMemory ? (aluOp == 7 ? 9 : 16) : 3;
        });

        // Ev,Gv (d=0,w=1)
        Opcodes.Register(0xC7, 0x01, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
            int reg = (modrm >> 3) & 7;
            ushort result = ComputeAlu16(aluOp, ReadRm16(rm), GetReg16(reg));
            if (aluOp != 7)
            {
                if (_exactTimingEnabled && rm.IsMemory) AdvancePrefetchCycles(7);
                WriteRm16(rm, result, deferT4: _exactTimingEnabled && rm.IsMemory);
                if (_exactTimingEnabled && rm.IsMemory) _exactStepCyclesFollowTrace = true;
            }
            _extraCyclesThisStep += rm.IsMemory ? (aluOp == 7 ? 9 : 16) : 3;
        });

        // Gb,Eb (d=1,w=0) — reg is the destination, so a memory r/m pays the lighter "reg,mem"
        // rate (9+EA) instead.
        Opcodes.Register(0xC7, 0x02, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
            int reg = (modrm >> 3) & 7;
            byte result = ComputeAlu8(aluOp, GetReg8(reg), ReadRm8(rm));
            if (aluOp != 7) SetReg8(reg, result);
            _extraCyclesThisStep += rm.IsMemory ? 9 : 3;
        });

        // Gv,Ev (d=1,w=1)
        Opcodes.Register(0xC7, 0x03, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
            int reg = (modrm >> 3) & 7;
            ushort result = ComputeAlu16(aluOp, GetReg16(reg), ReadRm16(rm));
            if (aluOp != 7) SetReg16(reg, result);
            _extraCyclesThisStep += rm.IsMemory ? 9 : 3;
        });

        // AL,Ib
        Opcodes.Register(0xC7, 0x04, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte result = ComputeAlu8(aluOp, _state.AL, ReadImm8());
            if (aluOp != 7) _state.AL = result;
        });

        // eAX,Iv
        Opcodes.Register(0xC7, 0x05, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            ushort result = ComputeAlu16(aluOp, _state.AX, ReadImm16());
            if (aluOp != 7) _state.AX = result;
        });

        // The 0x_6/0x_7/0x_E/0x_F "special" slots within 0x00-0x3F not covered by the mask above —
        // segment-register PUSH/POP for ALU-op-index 0-3, BCD adjusts for ALU-op-index 4-7.
        // (0x26/0x2E/0x36/0x3E — the segment-override prefixes — are consumed entirely in
        // ExecuteOneInstruction's prefix loop and never reach this table.)
        Opcodes.Register(0xFF, (byte)0x06, opcode => PushOperand16(_state.ES));
        Opcodes.Register(0xFF, (byte)0x07, opcode => _state.ES = PopOperand16());
        Opcodes.Register(0xFF, (byte)0x0E, opcode => PushOperand16(_state.CS));
        Opcodes.Register(0xFF, (byte)0x0F, opcode => { _state.CS = PopOperand16(); FlushPrefetchQueue(); }); // undocumented "POP CS"
        Opcodes.Register(0xFF, (byte)0x16, opcode => PushOperand16(_state.SS));
        Opcodes.Register(0xFF, (byte)0x17, opcode => { _state.SS = PopOperand16(); _maskableInterruptShadow = true; _suppressSingleStep = true; });
        Opcodes.Register(0xFF, (byte)0x1E, opcode => PushOperand16(_state.DS));
        Opcodes.Register(0xFF, (byte)0x1F, opcode => _state.DS = PopOperand16());
        Opcodes.Register(0xFF, (byte)0x27, opcode => Daa());
        Opcodes.Register(0xFF, (byte)0x2F, opcode => Das());
        Opcodes.Register(0xFF, (byte)0x37, opcode => Aaa());
        Opcodes.Register(0xFF, (byte)0x3F, opcode => Aas());
    }

    // --- data transfer: MOV family, XCHG, LEA, LDS/LES, PUSH/POP reg, IN/OUT, misc accumulator ops ---

    // perf-reviewed 2026-12-22: MOV/TEST/JMP Release, 250k steps, median of five best-of-five:
    // fast 39.67 -> 39.94 ms, exact 74.22 -> 77.60 ms, 0 B; XCHG also schedules intervening fetches.
    private void RegisterDataTransfer()
    {
        // MOV to r/m: register-to-register is 2 either direction; a memory destination costs 9+EA
        // (this direction), a memory source costs 8+EA (the Gb,Eb/Gv,Ev direction below) — same
        // register-vs-memory resolution-after-ModR/M-decode reasoning as the ALU family above.
        // perf-reviewed 2026-12-22: MOV memory/JMP Release, 250k steps, 0 B;
        // fast 45.73→45.87 ms, exact 87.83→95.53 ms; write arbitration follows the register transfer.
        Opcodes.Register(0xFF, (byte)0x88, opcode =>
        {
            byte modrm = ReadModRm8(); var rm = DecodeRm(modrm);
            bool timedMemory = _exactTimingEnabled && _is8088 && rm.IsMemory;
            if (timedMemory) { _euBusRequestTState = _stepTraceTState + 1; ConsumeEuMemoryRequest(); }
            WriteRm8(rm, GetReg8((modrm >> 3) & 7), deferT4: timedMemory);
            if (timedMemory) _exactStepCyclesFollowTrace = true;
            if (_exactTimingEnabled && _is8088 && !rm.IsMemory) CompleteRegisterInstruction();
            _extraCyclesThisStep += rm.IsMemory ? 9 : 2;
        }); // MOV Eb,Gb
        Opcodes.Register(0xFF, (byte)0x89, opcode =>
        {
            byte modrm = ReadModRm8(); var rm = DecodeRm(modrm);
            bool timedMemory = _exactTimingEnabled && _is8088 && rm.IsMemory;
            if (timedMemory) { _euBusRequestTState = _stepTraceTState + 1; ConsumeEuMemoryRequest(); }
            WriteRm16(rm, GetReg16((modrm >> 3) & 7), deferT4: timedMemory);
            if (timedMemory) _exactStepCyclesFollowTrace = true;
            if (_exactTimingEnabled && _is8088 && !rm.IsMemory) CompleteRegisterInstruction();
            _extraCyclesThisStep += rm.IsMemory ? 9 : 2;
        }); // MOV Ev,Gv
        Opcodes.Register(0xFF, (byte)0x8A, opcode =>
        {
            byte modrm = ReadModRm8();
            bool timedMemory = _exactTimingEnabled && _is8088 && (modrm >> 6) != 3;
            var rm = DecodeRm(modrm, scheduleMemoryRead: timedMemory);
            SetReg8((modrm >> 3) & 7, ReadRm8(rm));
            if (timedMemory)
            {
                AdvancePrefetchCycles(2);
                _exactStepCyclesFollowTrace = true;
            }
            if (_exactTimingEnabled && _is8088 && !rm.IsMemory) CompleteRegisterInstruction();
            _extraCyclesThisStep += rm.IsMemory ? 8 : 2;
        }); // MOV Gb,Eb
        // perf-reviewed 2026-12-22: MOV/JMP Release, 250k steps, 0 B; see pc.md.
        Opcodes.Register(0xFF, (byte)0x8B, opcode => // MOV Gv,Ev
        {
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
            SetReg16((modrm >> 3) & 7, ReadRm16(rm));
            if (_exactTimingEnabled && _is8088 && !rm.IsMemory) CompleteRegisterInstruction();
            if (_exactTimingEnabled && rm.IsMemory)
            {
                // The destination register is loaded after the operand bus transfers.
                AdvancePrefetchCycles(2);
                _exactStepCyclesFollowTrace = true;
            }
            _extraCyclesThisStep += rm.IsMemory ? 8 : 2;
        });
        Opcodes.Register(0xFF, (byte)0x8C, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); WriteRm16(rm, GetSegReg((modrm >> 3) & 7)); _extraCyclesThisStep += rm.IsMemory ? 9 : 2; }); // MOV Ew,Sw
        Opcodes.Register(0xFF, (byte)0x8E, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); var segment = (modrm >> 3) & 7; SetSegReg(segment, ReadRm16(rm)); if ((segment & 3) == 2) { _maskableInterruptShadow = true; _suppressSingleStep = true; } _extraCyclesThisStep += rm.IsMemory ? 8 : 2; }); // MOV Sw,Ew
        Opcodes.Register(0xFF, (byte)0x8D, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); SetReg16((modrm >> 3) & 7, rm.Offset); _extraCyclesThisStep += 2; }); // LEA Gv,M (always memory by definition — the 2 here is on top of the EA cost already added)
        Opcodes.Register(0xFF, (byte)0x8F, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); WriteRm16(rm, Pop16()); _extraCyclesThisStep += rm.IsMemory ? 17 : 8; }); // POP Ev

        Opcodes.Register(0xFF, (byte)0x86, opcode => // XCHG Gb,Eb
        {
            byte modrm = ReadModRm8();
            bool timedMemory = _exactTimingEnabled && _is8088 && (modrm >> 6) != 3;
            var rm = DecodeRm(modrm, scheduleMemoryRead: timedMemory);
            int reg = (modrm >> 3) & 7;
            byte a = ReadRm8(rm), b = GetReg8(reg);
            if (timedMemory)
            {
                AdvancePrefetchCycles(8);
                WriteRm8(rm, b, deferT4: true);
                _exactStepCyclesFollowTrace = true;
            }
            else WriteRm8(rm, b);
            SetReg8(reg, a);
            _extraCyclesThisStep += rm.IsMemory ? 17 : 4;
        });
        Opcodes.Register(0xFF, (byte)0x87, opcode => // XCHG Gv,Ev
        {
            byte modrm = ReadModRm8();
            bool timedMemory = _exactTimingEnabled && _is8088 && (modrm >> 6) != 3;
            var rm = DecodeRm(modrm, scheduleMemoryRead: timedMemory);
            int reg = (modrm >> 3) & 7;
            ushort a = ReadRm16(rm), b = GetReg16(reg);
            if (timedMemory)
            {
                AdvancePrefetchCycles(8);
                WriteRm16(rm, b, deferT4: true);
                _exactStepCyclesFollowTrace = true;
            }
            else WriteRm16(rm, b);
            SetReg16(reg, a);
            _extraCyclesThisStep += rm.IsMemory ? 17 : 4;
        });
        // XCHG eCX/eDX/.../eDI,eAX (0x91-0x97); reg=0 (0x90) naturally becomes NOP (AX<->AX)
        Opcodes.Register(0xF8, (byte)0x90, opcode =>
        {
            int reg = opcode & 7;
            ushort a = _state.AX, b = GetReg16(reg);
            _state.AX = b;
            SetReg16(reg, a);
        });

        Opcodes.Register(0xFF, (byte)0x84, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); SetLogicFlags(ReadRm8(rm) & GetReg8((modrm >> 3) & 7), false); _extraCyclesThisStep += rm.IsMemory ? 9 : 3; }); // TEST Gb,Eb
        Opcodes.Register(0xFF, (byte)0x85, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); SetLogicFlags(ReadRm16(rm) & GetReg16((modrm >> 3) & 7), true); _extraCyclesThisStep += rm.IsMemory ? 9 : 3; }); // TEST Gv,Ev
        Opcodes.Register(0xFF, (byte)0xA8, opcode => SetLogicFlags(_state.AL & ReadImm8(), false)); // TEST AL,Ib
        Opcodes.Register(0xFF, (byte)0xA9, opcode => SetLogicFlags(_state.AX & ReadImm16(), true)); // TEST eAX,Iv

        Opcodes.Register(0xFF, (byte)0xC4, opcode => // LES Gv,Mp — memory-only by definition
        {
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm);
            ushort off = ReadRm16(rm);
            ushort seg = ReadMem16(rm.Segment, (ushort)(rm.Offset + 2));
            SetReg16((modrm >> 3) & 7, off);
            _state.ES = seg;
            _extraCyclesThisStep += 16;
        });
        Opcodes.Register(0xFF, (byte)0xC5, opcode => // LDS Gv,Mp
        {
            byte modrm = ReadModRm8();
            var rm = DecodeRm(modrm);
            ushort off = ReadRm16(rm);
            ushort seg = ReadMem16(rm.Segment, (ushort)(rm.Offset + 2));
            SetReg16((modrm >> 3) & 7, off);
            _state.DS = seg;
            _extraCyclesThisStep += 16;
        });

        Opcodes.Register(0xFF, (byte)0xC6, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); WriteRm8(rm, ReadImm8()); _extraCyclesThisStep += rm.IsMemory ? 10 : 4; }); // MOV Eb,Ib
        Opcodes.Register(0xFF, (byte)0xC7, opcode => { byte modrm = ReadModRm8(); var rm = DecodeRm(modrm); WriteRm16(rm, ReadImm16()); _extraCyclesThisStep += rm.IsMemory ? 10 : 4; }); // MOV Ev,Iv

        Opcodes.Register(0xF8, (byte)0xB0, opcode => SetReg8(opcode & 7, ReadImm8())); // MOV reg8,Ib
        Opcodes.Register(0xF8, (byte)0xB8, opcode => SetReg16(opcode & 7, ReadImm16())); // MOV reg16,Iv

        // MOV AL/AX <-> [Ob]/[Ov] — direct address, DS-default, overridable
        Opcodes.Register(0xFF, (byte)0xA0, opcode => { ushort addr = ReadImm16(); _state.AL = ReadMem8(_segmentOverride ?? _state.DS, addr); });
        Opcodes.Register(0xFF, (byte)0xA1, opcode => { ushort addr = ReadImm16(); _state.AX = ReadMem16(_segmentOverride ?? _state.DS, addr); });
        Opcodes.Register(0xFF, (byte)0xA2, opcode => { ushort addr = ReadImm16(); WriteMem8(_segmentOverride ?? _state.DS, addr, _state.AL); });
        Opcodes.Register(0xFF, (byte)0xA3, opcode => { ushort addr = ReadImm16(); WriteMem16(_segmentOverride ?? _state.DS, addr, _state.AX); });

        Opcodes.Register(0xFF, (byte)0x98, opcode => _state.AX = (ushort)(sbyte)_state.AL); // CBW
        Opcodes.Register(0xFF, (byte)0x99, opcode => _state.DX = (_state.AX & 0x8000) != 0 ? (ushort)0xFFFF : (ushort)0x0000); // CWD

        // WAIT — gates on the injected coprocessor's Busy when one is present; stays a genuine
        // no-op when absent (today's behavior). Intel8087Cpu computes synchronously (no real
        // concurrency in this emulator), so Busy is always false by the time WAIT could observe
        // it — the gate is here for interface-shape completeness with real hardware's WAIT/BUSY
        // polling, not because this emulator needs it to actually block. See
        // docs/intel-8087/02-esc-interface.md.
        Opcodes.Register(0xFF, (byte)0x9B, opcode => { if (_coprocessor is not null) { _coprocessor.OnWait(); _extraCyclesThisStep += _coprocessor.DrainBusyCycles(); } }); // WAIT
        Opcodes.Register(0xFF, (byte)0x9C, opcode => PushOperand16(_state.Flags)); // PUSHF
        Opcodes.Register(0xFF, (byte)0x9D, opcode => { _state.Flags = PopOperand16(); _suppressSingleStep = true; }); // POPF
        Opcodes.Register(0xFF, (byte)0x9E, opcode => // SAHF: AH -> low byte of flags
        {
            byte ah = _state.AH;
            _state.SF = (ah & 0x80) != 0;
            _state.ZF = (ah & 0x40) != 0;
            _state.AF = (ah & 0x10) != 0;
            _state.PF = (ah & 0x04) != 0;
            _state.CF = (ah & 0x01) != 0;
        });
        Opcodes.Register(0xFF, (byte)0x9F, opcode => // LAHF: low byte of flags -> AH
        {
            _state.AH = (byte)((_state.SF ? 0x80 : 0) | (_state.ZF ? 0x40 : 0) | (_state.AF ? 0x10 : 0) | (_state.PF ? 0x04 : 0) | 0x02 | (_state.CF ? 0x01 : 0));
            if (_exactTimingEnabled && !_is8088)
            {
                // LAHF takes two clocks in the 8086 microcode (Reenigne's disassembly).
                AdvancePrefetchCycles(2);
                _exactStepCyclesFollowTrace = true;
            }
        });

        Opcodes.Register(0xFF, (byte)0xD7, opcode => _state.AL = ReadMem8(_segmentOverride ?? _state.DS, (ushort)(_state.BX + _state.AL))); // XLAT
        Opcodes.Register(0xFF, (byte)0xD6, opcode => _state.AL = _state.CF ? (byte)0xFF : (byte)0x00); // SALC (undocumented)

        Opcodes.Register(0xF8, (byte)0x40, opcode => SetReg16(opcode & 7, Inc16(GetReg16(opcode & 7)))); // INC reg16
        Opcodes.Register(0xF8, (byte)0x48, opcode => SetReg16(opcode & 7, Dec16(GetReg16(opcode & 7)))); // DEC reg16
        Opcodes.Register(0xF8, (byte)0x50, opcode => // PUSH reg16 — SP is pushed after decrementing
        {
            int reg = opcode & 7;
            if (reg == 4) PushOperand16((ushort)(_state.SP - 2));
            else PushOperand16(GetReg16(reg));
        });
        Opcodes.Register(0xF8, (byte)0x58, opcode => SetReg16(opcode & 7, PopOperand16())); // POP reg16

        Opcodes.Register(0xFF, (byte)0xE4, opcode => _state.AL = _ports.ReadByte(ReadImm8())); // IN AL,Ib
        Opcodes.Register(0xFF, (byte)0xE5, opcode => _state.AX = _ports.ReadWord(ReadImm8())); // IN eAX,Ib
        Opcodes.Register(0xFF, (byte)0xE6, opcode => _ports.WriteByte(ReadImm8(), _state.AL)); // OUT Ib,AL
        Opcodes.Register(0xFF, (byte)0xE7, opcode => _ports.WriteWord(ReadImm8(), _state.AX)); // OUT Ib,eAX
        Opcodes.Register(0xFF, (byte)0xEC, opcode => _state.AL = _ports.ReadByte(_state.DX)); // IN AL,DX
        Opcodes.Register(0xFF, (byte)0xED, opcode => _state.AX = _ports.ReadWord(_state.DX)); // IN eAX,DX
        Opcodes.Register(0xFF, (byte)0xEE, opcode => _ports.WriteByte(_state.DX, _state.AL)); // OUT DX,AL
        Opcodes.Register(0xFF, (byte)0xEF, opcode => _ports.WriteWord(_state.DX, _state.AX)); // OUT DX,eAX
    }

    // --- GRP1-GRP5: ModR/M's reg field as a second dispatch layer — see docs/emulation/archive/tasks/E24-cpu-8086.md ---

    private void RegisterGroups()
    {
        Opcodes.Register(0xFF, (byte)0x80, opcode => ExecuteGrp1(word: false, byteImmediate: false)); // Eb,Ib
        Opcodes.Register(0xFF, (byte)0x81, opcode => ExecuteGrp1(word: true, byteImmediate: false)); // Ev,Iv
        Opcodes.Register(0xFF, (byte)0x82, opcode => ExecuteGrp1(word: false, byteImmediate: false)); // Eb,Ib — documented duplicate of 0x80
        Opcodes.Register(0xFF, (byte)0x83, opcode => ExecuteGrp1(word: true, byteImmediate: true)); // Ev,Ib (sign-extended)

        Opcodes.Register(0xFF, (byte)0xD0, opcode => ExecuteGrp2(word: false, useCl: false));
        Opcodes.Register(0xFF, (byte)0xD1, opcode => ExecuteGrp2(word: true, useCl: false));
        Opcodes.Register(0xFF, (byte)0xD2, opcode => ExecuteGrp2(word: false, useCl: true));
        Opcodes.Register(0xFF, (byte)0xD3, opcode => ExecuteGrp2(word: true, useCl: true));

        Opcodes.Register(0xFF, (byte)0xF6, opcode => ExecuteGrp3(word: false));
        Opcodes.Register(0xFF, (byte)0xF7, opcode => ExecuteGrp3(word: true));

        Opcodes.Register(0xFF, (byte)0xFE, opcode => ExecuteGrp4());
        Opcodes.Register(0xFF, (byte)0xFF, opcode => ExecuteGrp5());
    }

    private void CompleteRegisterInstruction()
    {
        // The register operation completes before the next opcode handoff.
        if (_prefetchCount != 0) AdvancePrefetchCycles(1);
        while (_prefetchCount == 0) AdvancePrefetchCycles(1);
        if (_lastStepBusTrace.Count != 0 && _lastStepBusTrace[^1].Phase == 4) AdvancePrefetchCycles(1);
        _exactStepCyclesFollowTrace = true;
    }

    // perf-reviewed 2026-12-23: memory GRP1/JMP, 100k steps, median of three best-of-five, 0 B:
    // 8086 ADD fast 12.97→13.35 ms, exact 34.82→36.53; CMP fast 13.32→13.61, exact 30.22→32.91.
    private void ExecuteGrp1(bool word, bool byteImmediate)
    {
        byte modrm = ReadModRm8();
        int aluOp = (modrm >> 3) & 7;
        // The memory form overlaps code fetch with the operand read and writeback.
        bool timedMemory = _exactTimingEnabled && (modrm >> 6) != 3;
        bool timed = _exactTimingEnabled && (_is8088 || timedMemory);
        var rm = DecodeRm(modrm, scheduleMemoryRead: timedMemory, earlyDirectRead: true);
        if (word)
        {
            ushort dest = ReadRm16(rm);
            ushort src = byteImmediate
                ? (ushort)(short)(sbyte)(timed ? ReadGrp1ByteImmediate() : ReadImm8())
                : timed ? ReadGrp1WordImmediate() : ReadImm16();
            ushort result = ComputeAlu16(aluOp, dest, src);
            if (aluOp != 7)
            {
                if (timedMemory) ScheduleGrp1Write(word && !byteImmediate);
                WriteRm16(rm, result, deferT4: timedMemory);
            }
        }
        else
        {
            byte dest = ReadRm8(rm);
            byte src = timed ? ReadGrp1ByteImmediate() : ReadImm8();
            byte result = ComputeAlu8(aluOp, dest, src);
            if (aluOp != 7)
            {
                if (timedMemory) ScheduleGrp1Write(false);
                WriteRm8(rm, result, deferT4: timedMemory);
            }
        }
        if (timedMemory && aluOp == 7)
        {
            // The 8086 can fetch both immediate bytes in one bus transfer.
            AdvancePrefetchCycles(word && !byteImmediate ? (_is8088 ? 5 : 3) : 4);
            _exactStepCyclesFollowTrace = true;
        }
        if (timed && !rm.IsMemory)
        {
            // M -> tmpA, then Σ -> M with RNI. A fetched byte is available to the EU after T4.
            AdvancePrefetchCycles(2);
            while (_prefetchCount == 0) AdvancePrefetchCycles(1);
            if (_lastStepBusTrace.Count != 0 && _lastStepBusTrace[^1].Phase == 4) AdvancePrefetchCycles(1);
            _exactStepCyclesFollowTrace = true;
        }
        _extraCyclesThisStep += rm.IsMemory ? (aluOp == 7 ? 10 : 17) : 4; // CMP r/m,imm is 10+EA.
    }

    private byte ReadGrp1ByteImmediate()
    {
        AdvancePrefetchCycles(1);
        // The following EU delay is advanced together with the write or CMP phase.
        return ReadImm8(currentCycleQueuePop: true);
    }

    private ushort ReadGrp1WordImmediate()
    {
        AdvancePrefetchCycles(1);
        byte low = ReadImm8(currentCycleQueuePop: true);
        AdvancePrefetchCycles(1);
        byte high = ReadImm8(currentCycleQueuePop: true);
        return (ushort)(low | (high << 8));
    }

    // perf-reviewed 2026-12-22: GRP1 memory/JMP Release, 100k steps, median of nine best-of-five:
    // byte fast 15.09→15.11 ms, exact 38.03→36.14 ms; word fast 13.46→13.77 ms, exact 44.16→43.21 ms; 0 B.
    private void ScheduleGrp1Write(bool wordImmediate)
    {
        // The immediate-byte path leaves the BIU time to fetch code before the write request.
        _euBusRequestTState = _stepTraceTState + (wordImmediate ? 2 : 4);
        AdvancePrefetchCycles(wordImmediate ? 6 : 7);
        ConsumeEuMemoryRequest();
        _exactStepCyclesFollowTrace = true;
    }


    // perf-reviewed 2026-12-23: memory shift/JMP, 100k steps, median of three best-of-five, 0 B:
    // 8086 fixed fast 12.62→12.66 ms, exact 32.56→34.30; CL fast 12.60→12.79, exact 41.46→44.26.
    private void ExecuteGrp2(bool word, bool useCl)
    {
        byte modrm = ReadModRm8();
        int op = (modrm >> 3) & 7;
        bool timedMemory = _exactTimingEnabled && (!useCl || !_is8088) && (modrm >> 6) != 3;
        // The 8086 can fetch the displacement pair before EAFINISH even when the
        // queue is short at ModR/M handoff. The read request then overlaps EAFINISH.
        var rm = DecodeRm(modrm, scheduleMemoryRead: timedMemory, earlyDirectRead: !_is8088 || _prefetchCount >= 2);
        int count = useCl ? _state.CL : 1;
        // Shift/rotate: 2(reg)/15(mem) for a fixed shift-by-1; 8(reg)/20(mem) plus 4 per bit of
        // the CL-supplied count otherwise — the one genuinely count-dependent (not just
        // taken/not-taken) cost in this repo so far.
        _extraCyclesThisStep += useCl ? (rm.IsMemory ? 20 : 8) + 4 * count : (rm.IsMemory ? 15 : 2);
        ushort value = word ? ExecuteShift16(op, ReadRm16(rm), count) : ExecuteShift8(op, ReadRm8(rm), count);
        if (timedMemory)
        {
            // The CL form adds setup and a four-clock loop per bit before writeback.
            if (useCl) AdvancePrefetchCycles(5 + 4 * count);
            // The write request overlaps the next code fetch at T2.
            _euBusRequestTState = _stepTraceTState + 1;
            AdvancePrefetchCycles(6);
            ConsumeEuMemoryRequest();
            _exactStepCyclesFollowTrace = true;
        }
        if (word) WriteRm16(rm, value, deferT4: timedMemory);
        else WriteRm8(rm, (byte)value, deferT4: timedMemory);
        if (_exactTimingEnabled && _is8088 && !useCl && !rm.IsMemory)
        {
            // M -> tmpB overlaps the ModR/M handoff, then Σ -> M runs with RNI.
            if (_prefetchCount != 0) AdvancePrefetchCycles(1);
            while (_prefetchCount == 0) AdvancePrefetchCycles(1);
            if (_lastStepBusTrace.Count != 0 && _lastStepBusTrace[^1].Phase == 4) AdvancePrefetchCycles(1);
            _exactStepCyclesFollowTrace = true;
        }
    }

    /// <summary>
    /// GRP3's sub-opcodes (selected by ModR/M's reg field) have wildly different costs — TEST/NOT/
    /// NEG are fixed, MUL/IMUL/DIV/IDIV are genuinely data-dependent (their own real range spans
    /// dozens of cycles depending on operand bit patterns — see docs/emulation/archive/tasks/E24-cpu-8086.md).
    /// This models each as the LOW END of its documented register-operand range; Intel's table
    /// specifies a further +6 clocks for memory operands, while exact data-dependent timing remains
    /// unavailable without a measured 8086 or a validated microcode-level model. Effective-address
    /// cost is added separately by <see cref="DecodeRm"/>.
    /// </summary>
    private void ExecuteGrp3(bool word)
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        if (reg == 1) reg = 0; // undocumented alias -> TEST
        var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
        bool mem = rm.IsMemory;
        if (word)
        {
            ushort v = ReadRm16(rm);
            switch (reg)
            {
                case 0:
                {
                    ushort immediate = _exactTimingEnabled ? ReadImmediate16() : ReadImm16();
                    SetLogicFlags(v & immediate, true);
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(2);
                        _exactStepCyclesFollowTrace = true;
                    }
                    else if (_exactTimingEnabled && _is8088) CompleteRegisterInstruction();
                    else _extraCyclesThisStep += mem ? 11 : 5;
                    break;
                } // TEST
                case 2:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm16(rm, Not16(v), deferT4: _exactTimingEnabled && mem);
                    _extraCyclesThisStep += mem ? 16 : 3;
                    break;
                case 3:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm16(rm, Neg16(v), deferT4: _exactTimingEnabled && mem);
                    _extraCyclesThisStep += mem ? 16 : 3;
                    break;
                // The +6 memory-operand premium is added after the operation; EA is tracked by DecodeRm.
                case 4:
                {
                    ushort accumulator = _state.AX;
                    Mul16(v);
                    AddGrp3ExecutionCycles(_exactTimingEnabled
                        ? 118 + BitOperations.PopCount((uint)accumulator) - (_state.DX != 0 ? 1 : 0)
                        : 118, mem);
                    break;
                }
                case 5:
                {
                    short accumulator = (short)_state.AX;
                    short source = (short)v;
                    Imul16(v);
                    var cycles = 128;
                    if (_exactTimingEnabled)
                    {
                        var signFlag = (accumulator < 0) ^ (source < 0) ^ (_repPrefix != RepPrefix.None);
                        cycles += BitOperations.PopCount((uint)Math.Abs((int)accumulator))
                            + (accumulator < 0 ? 2 : 0) - (source < 0 ? 1 : 0)
                            + (signFlag ? 12 : 0) - (_state.CF ? 1 : 0)
                            - (signFlag && source == short.MinValue ? 1 : 0);
                    }
                    AddGrp3ExecutionCycles(cycles, mem);
                    break;
                }
                case 6:
                {
                    var highHalf = (uint)_state.DX;
                    var lowHalf = (uint)_state.AX;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Div16(v);
                    CompleteGrp3ExecutionCycles(_exactTimingEnabled
                        ? UnsignedDivideCycles(highHalf, lowHalf, v, 16)
                        : 144, mem, operationStartTState, extraCyclesAtOperationStart);
                    break;
                }
                case 7:
                {
                    var dividend = (int)(((uint)_state.DX << 16) | _state.AX);
                    var divisor = (short)v;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    var fault = Idiv16(v);
                    CompleteSignedDivide(fault, _exactTimingEnabled
                        ? SignedDivideCycles(dividend, divisor, 16, _repPrefix != RepPrefix.None && !mem)
                        : 165, mem, operationStartTState, extraCyclesAtOperationStart);
                    break;
                }
            }
        }
        else
        {
            byte v = ReadRm8(rm);
            switch (reg)
            {
                case 0:
                {
                    byte immediate = _exactTimingEnabled ? ReadImmediate8() : ReadImm8();
                    SetLogicFlags(v & immediate, false);
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(3);
                        _exactStepCyclesFollowTrace = true;
                    }
                    else if (_exactTimingEnabled && _is8088)
                    {
                        AdvancePrefetchCycles(1);
                        CompleteRegisterInstruction();
                    }
                    else _extraCyclesThisStep += mem ? 11 : 5;
                    break;
                }
                case 2:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm8(rm, Not8(v), deferT4: _exactTimingEnabled && mem);
                    _extraCyclesThisStep += mem ? 16 : 3;
                    break;
                case 3:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm8(rm, Neg8(v), deferT4: _exactTimingEnabled && mem);
                    _extraCyclesThisStep += mem ? 16 : 3;
                    break;
                case 4:
                {
                    byte accumulator = _state.AL;
                    Mul8(v);
                    AddGrp3ExecutionCycles(_exactTimingEnabled
                        ? 70 + BitOperations.PopCount((uint)accumulator) - (_state.AH != 0 ? 1 : 0)
                        : 70, mem);
                    break;
                }
                case 5:
                {
                    sbyte accumulator = (sbyte)_state.AL;
                    sbyte source = (sbyte)v;
                    Imul8(v);
                    var cycles = 80;
                    if (_exactTimingEnabled)
                    {
                        var signFlag = (accumulator < 0) ^ (source < 0) ^ (_repPrefix != RepPrefix.None);
                        cycles += BitOperations.PopCount((uint)Math.Abs((int)accumulator))
                            + (accumulator < 0 ? 2 : 0) - (source < 0 ? 1 : 0)
                            + (signFlag ? 12 : 0) - (_state.CF ? 1 : 0)
                            - (signFlag && source == sbyte.MinValue ? 1 : 0);
                    }
                    AddGrp3ExecutionCycles(cycles, mem);
                    break;
                }
                case 6:
                {
                    var highHalf = (uint)_state.AH;
                    var lowHalf = (uint)_state.AL;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Div8(v);
                    CompleteGrp3ExecutionCycles(_exactTimingEnabled
                        ? UnsignedDivideCycles(highHalf, lowHalf, v, 8)
                        : 80, mem, operationStartTState, extraCyclesAtOperationStart);
                    break;
                }
                case 7:
                {
                    var dividend = (short)_state.AX;
                    var divisor = (sbyte)v;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    var fault = Idiv8(v);
                    CompleteSignedDivide(fault, _exactTimingEnabled
                        ? SignedDivideCycles(dividend, divisor, 8, _repPrefix != RepPrefix.None && !mem)
                        : 101, mem, operationStartTState, extraCyclesAtOperationStart);
                    break;
                }
            }
        }

        if (mem && reg >= 4 && !_exactTimingEnabled) _extraCyclesThisStep += 6;
    }

    private void AddGrp3ExecutionCycles(int cycles, bool memoryOperand)
    {
        if (_exactTimingEnabled && memoryOperand)
        {
            AdvancePrefetchCycles(cycles - 1);
            _exactStepCyclesFollowTrace = true;
            return;
        }
        _extraCyclesThisStep += cycles;
    }

    private void CompleteGrp3ExecutionCycles(int cycles, bool memoryOperand, int operationStartTState,
        int extraCyclesAtOperationStart)
    {
        if (_exactTimingEnabled && memoryOperand)
        {
            var targetTState = operationStartTState + cycles - 1 +
                (_extraCyclesThisStep - extraCyclesAtOperationStart);
            AdvancePrefetchCycles(Math.Max(0, targetTState - _stepTraceTState));
            _exactStepCyclesFollowTrace = true;
            return;
        }
        _extraCyclesThisStep += cycles;
    }

    // perf-reviewed 2026-12-22: IDIV/JMP Release, 100k steps, median of nine best-of-five:
    // fast 13.97→14.13 ms, exact 49.98→50.75 ms; fault exact 48.05→51.34 ms, 0 B.
    private void CompleteSignedDivide(bool fault, int cycles, bool memoryOperand, int operationStartTState,
        int extraCyclesAtOperationStart)
    {
        if (fault && _exactTimingEnabled && _is8088)
        {
            // Existing divide timing includes five word bus transfers for INT 0.
            // Its 8088 sequence spans 61 clocks from the first vector read to IP's T3.
            const int interruptWordTransferCycles = 5 * 4;
            const int interruptSequenceCycles = 61;
            var divideEnd = memoryOperand ? operationStartTState + cycles - 1 : cycles + _extraCyclesThisStep;
            var vectorReadTState = divideEnd + interruptWordTransferCycles - interruptSequenceCycles;
            AdvancePrefetchCycles(Math.Max(0, vectorReadTState - _stepTraceTState));
            ServiceDivideInterrupt8088();
            _exactStepCyclesFollowTrace = true;
            return;
        }
        if (fault) ServiceFault(0);
        CompleteGrp3ExecutionCycles(cycles, memoryOperand, operationStartTState, extraCyclesAtOperationStart);
    }

    private void ServiceDivideInterrupt8088()
    {
        // INT 0 reads the vector before pushing FLAGS and CS; the first handler fetch
        // occurs between the CS and IP writes. Gaps follow the 8088 SST bus traces.
        var ip = ReadMem16(0, 0);
        DivideInterruptIdle(3);
        var cs = ReadMem16(0, 2);
        DivideInterruptIdle(4);
        Push16(_state.Flags);
        _state.IF = false;
        _state.TF = false;
        DivideInterruptIdle(6);
        Push16(_state.CS);
        DivideInterruptIdle(5);
        var returnIp = _state.IP;
        _state.IP = ip;
        _state.CS = cs;
        _state.Halted = false;
        FlushPrefetchQueue();
        var address = (uint)PhysicalAddress(cs, ip);
        byte opcode = 0;
        for (var phase = 1; phase <= 4; phase++)
        {
            if (phase == 3) opcode = _bus.Read(address);
            RecordBusTState(phase <= 2 ? "CODE" : "PASV", phase, address, phase == 3 ? opcode : null);
        }
        EnqueuePrefetchByte(cs, ip, opcode);
        Push16(returnIp, deferT4: true);
    }

    private void DivideInterruptIdle(int cycles)
    {
        ClearBusPreparation();
        for (var i = 0; i < cycles; i++) RecordIdleTState();
    }

    private void ExecuteGrp4()
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        var rm = DecodeRm(modrm);
        byte v = ReadRm8(rm);
        if (reg == 0) WriteRm8(rm, Inc8(v));
        else if (reg == 1) WriteRm8(rm, Dec8(v));
        else throw new NotSupportedException($"GRP4 reg={reg} has no defined 8086 instruction");
        _extraCyclesThisStep += rm.IsMemory ? 15 : 3;
    }

    // perf-reviewed 2026-12-23: 100k steps, median of nine best-of-five, 0 B.
    // 8086 INC fast 12.61→12.98 ms, exact 34.46→34.79; PUSH 16.33→16.39 / 31.27→32.22.
    // JMP 15.56→15.74 / 43.41→43.51; 8088 exact INC 39.78→39.06, PUSH 37.05→36.71, JMP 47.17→47.18.
    private void ExecuteGrp5()
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        if (reg == 7) reg = 6; // undocumented alias -> PUSH
        bool timed = _exactTimingEnabled && !_is8088 && (modrm >> 6) != 3 && reg is 0 or 1 or 6;
        var rm = DecodeRm(modrm, scheduleMemoryRead: timed, earlyDirectRead: true);
        bool mem = rm.IsMemory;
        switch (reg)
        {
            case 0:
            case 1:
                {
                    ushort value = ReadRm16(rm);
                    ushort result = reg == 0 ? Inc16(value) : Dec16(value);
                    if (timed) ScheduleGrp5Write(6);
                    WriteRm16(rm, result, deferT4: timed);
                    _extraCyclesThisStep += mem ? 15 : 3;
                    break;
                }
            case 2: { ushort target = ReadRm16(rm); Push16(_state.IP); _state.IP = target; FlushPrefetchQueue(); _extraCyclesThisStep += mem ? 21 : 16; break; } // CALL near indirect
            case 3: // CALL far indirect (Mp — memory only)
                {
                    ushort newIp = ReadRm16(rm);
                    ushort newCs = ReadMem16(rm.Segment, (ushort)(rm.Offset + 2));
                    Push16(_state.CS);
                    Push16(_state.IP);
                    _state.IP = newIp;
                    _state.CS = newCs;
                    FlushPrefetchQueue();
                    _extraCyclesThisStep += 37;
                    break;
                }

            case 4:
                {
                    ushort target = ReadRm16(rm);
                    if (_exactTimingEnabled && !_is8088 && mem) FinishIndirectJump(target);
                    else { _state.IP = target; FlushPrefetchQueue(); }
                    _extraCyclesThisStep += mem ? 18 : 11;
                    break;
                } // JMP near indirect
            case 5: // JMP far indirect (Mp)
                {
                    ushort newIp = ReadRm16(rm);
                    ushort newCs = ReadMem16(rm.Segment, (ushort)(rm.Offset + 2));
                    _state.IP = newIp;
                    _state.CS = newCs;
                    FlushPrefetchQueue();
                    _extraCyclesThisStep += 24;
                    break;
                }

            case 6: // PUSH r/m (SP pushed after decrement)
                if (!rm.IsMemory && rm.Register == 4) PushSp();
                else
                {
                    ushort value = ReadRm16(rm);
                    if (timed) ScheduleGrp5Write(7);
                    Push16(value, deferT4: timed);
                }
                _extraCyclesThisStep += mem ? 16 : 11;
                break;
        }
    }

    private void FinishIndirectJump(ushort target)
    {
        // SUSP allows an active transfer to finish; FLUSH discards unstarted prefetches.
        if (_prefetchTransferPhase != 0) AdvancePrefetchCycles(4 - _prefetchTransferPhase);
        if (_busPreparationOwner == BusOwner.Prefetch) ClearBusPreparation();
        for (int i = 0; i < 2; i++) RecordIdleTState();
        _state.IP = target;
        FlushPrefetchQueue();
        AdvancePrefetchCycles(8);
        _exactStepCyclesFollowTrace = true;
    }

    private void ScheduleGrp5Write(int cycles)
    {
        // INC/DEC computes the result and PUSH computes SP-2 before requesting the write.
        _euBusRequestTState = _stepTraceTState + cycles - 4;
        AdvancePrefetchCycles(cycles);
        ConsumeEuMemoryRequest();
        _exactStepCyclesFollowTrace = true;
    }
}
