using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Opcode registration: ALU family, data transfer, GRP1-GRP5.</summary>
public sealed partial class Cpu80286
{
    // --- ADD/OR/ADC/SBB/AND/SUB/XOR/CMP base-opcode-space family (0x00-0x3F) + the per-ALU-op
    // "special" slots (segment PUSH/POP, BCD adjusts) that share the same 8-opcode-per-op shape ---

    private void RegisterAluFamily()
    {
        // Eb,Gb (d=0,w=0) — mask=0xC7 leaves bits 5-3 (the ALU op) and bits 7-6=00 free/fixed.
        // The manual gives total costs of 2 clocks for register operands and 7 for memory operands.
        // Resolved here, not via BaseCycles,
        // since register-vs-memory only becomes known after decoding ModR/M's mod field.
        Opcodes.Register(0xC7, 0x00, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            byte result = ComputeAlu8(aluOp, ReadRm8(rm), GetReg8(reg));
            if (aluOp != 7) WriteRm8(rm, result);
            _extraCyclesThisStep += (rm.IsMemory ? 7 : 2) - addressCycles;
        });

        // Ev,Gv (d=0,w=1)
        Opcodes.Register(0xC7, 0x01, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            ushort result = ComputeAlu16(aluOp, ReadRm16(rm), GetReg16(reg));
            if (aluOp != 7) WriteRm16(rm, result);
            _extraCyclesThisStep += (rm.IsMemory ? 7 : 2) - addressCycles;
        });

        // Gb,Eb (d=1,w=0) — reg is the destination, so a memory r/m pays the lighter "reg,mem"
        // rate (9+EA) instead.
        Opcodes.Register(0xC7, 0x02, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            byte result = ComputeAlu8(aluOp, GetReg8(reg), ReadRm8(rm));
            if (aluOp != 7) SetReg8(reg, result);
            _extraCyclesThisStep += (rm.IsMemory ? 7 : 2) - addressCycles;
        });

        // Gv,Ev (d=1,w=1)
        Opcodes.Register(0xC7, 0x03, opcode =>
        {
            int aluOp = (opcode >> 3) & 7;
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            ushort result = ComputeAlu16(aluOp, GetReg16(reg), ReadRm16(rm));
            if (aluOp != 7) SetReg16(reg, result);
            _extraCyclesThisStep += (rm.IsMemory ? 7 : 2) - addressCycles;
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
        Opcodes.Register(0xFF, (byte)0x06, opcode => Push16(_state.ES));
        Opcodes.Register(0xFF, (byte)0x07, opcode => SetSegReg(0, Pop16()));
        Opcodes.Register(0xFF, (byte)0x0E, opcode => Push16(_state.CS));
        Opcodes.Register(0xFF, (byte)0x0F, opcode => { { var cs = Pop16(); if (_state.ProtectedModeEnabled) _state.CS = cs; else SetSegmentSelector(1, cs, RealModeSegmentCache(1, cs)); } FlushPrefetchQueue(); }); // undocumented "POP CS"
        Opcodes.Register(0xFF, (byte)0x16, opcode => Push16(_state.SS));
        Opcodes.Register(0xFF, (byte)0x17, opcode => { SetSegReg(2, Pop16()); _maskableInterruptShadow = true; _suppressSingleStep = true; });
        Opcodes.Register(0xFF, (byte)0x1E, opcode => Push16(_state.DS));
        Opcodes.Register(0xFF, (byte)0x1F, opcode => SetSegReg(3, Pop16()));
        Opcodes.Register(0xFF, (byte)0x27, opcode => Daa());
        Opcodes.Register(0xFF, (byte)0x2F, opcode => Das());
        Opcodes.Register(0xFF, (byte)0x37, opcode => Aaa());
        Opcodes.Register(0xFF, (byte)0x3F, opcode => Aas());
    }

    // --- data transfer: MOV family, XCHG, LEA, LDS/LES, PUSH/POP reg, IN/OUT, misc accumulator ops ---

    private void RegisterDataTransfer()
    {
        // MOV to r/m: register-to-register is 2 either direction; a memory destination costs 9+EA
        // (this direction), a memory source costs 8+EA (the Gb,Eb/Gv,Ev direction below) — same
        // register-vs-memory resolution-after-ModR/M-decode reasoning as the ALU family above.
        Opcodes.Register(0xFF, (byte)0x88, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; WriteRm8(rm, GetReg8((modrm >> 3) & 7)); _extraCyclesThisStep += (rm.IsMemory ? 3 : 2) - ea; }); // MOV Eb,Gb
        Opcodes.Register(0xFF, (byte)0x89, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; WriteRm16(rm, GetReg16((modrm >> 3) & 7)); _extraCyclesThisStep += (rm.IsMemory ? 3 : 2) - ea; }); // MOV Ev,Gv
        Opcodes.Register(0xFF, (byte)0x8A, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; SetReg8((modrm >> 3) & 7, ReadRm8(rm)); _extraCyclesThisStep += (rm.IsMemory ? 5 : 2) - ea; }); // MOV Gb,Eb
        Opcodes.Register(0xFF, (byte)0x8B, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; SetReg16((modrm >> 3) & 7, ReadRm16(rm)); _extraCyclesThisStep += (rm.IsMemory ? 5 : 2) - ea; }); // MOV Gv,Ev
        Opcodes.Register(0xFF, (byte)0x8C, opcode =>
        {
            byte modrm = ReadModRm8();
            int segment = (modrm >> 3) & 7;
            if (segment > 3) { RaiseUndefinedOpcode(); return; }
            int before = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - before;
            WriteRm16(rm, GetSegReg(segment));
            _extraCyclesThisStep += (rm.IsMemory ? 3 : 2) - addressCycles;
        }); // MOV Ew,Sw
        Opcodes.Register(0xFF, (byte)0x8E, opcode =>
        {
            byte modrm = ReadModRm8();
            int segment = (modrm >> 3) & 7;
            if (segment is 1 or > 3) { RaiseUndefinedOpcode(); return; }
            int before = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - before;
            SetSegReg(segment, ReadRm16(rm));
            if (segment == 2) { _maskableInterruptShadow = true; _suppressSingleStep = true; }
            _extraCyclesThisStep += (rm.IsMemory ? 5 : 2) - addressCycles;
        }); // MOV Sw,Ew
        Opcodes.Register(0xFF, (byte)0x8D, opcode =>
        {
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            if (!rm.IsMemory) { RaiseUndefinedOpcode(); return; }
            SetReg16((modrm >> 3) & 7, rm.Offset);
            _extraCyclesThisStep += 3 - addressCycles;
        }); // LEA Gv,M
        Opcodes.Register(0xFF, (byte)0x8F, opcode =>
        {
            byte modrm = ReadModRm8();
            if (((modrm >> 3) & 7) != 0) { RaiseUndefinedOpcode(); return; }
            int before = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - before;
            WriteRm16(rm, Pop16());
            _extraCyclesThisStep += 5 - addressCycles;
        }); // POP Ev

        Opcodes.Register(0xFF, (byte)0x86, opcode => // XCHG Gb,Eb
        {
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            byte a = ReadRm8(rm), b = GetReg8(reg);
            WriteRm8(rm, b);
            SetReg8(reg, a);
            _extraCyclesThisStep += (rm.IsMemory ? 5 : 3) - addressCycles;
        });
        Opcodes.Register(0xFF, (byte)0x87, opcode => // XCHG Gv,Ev
        {
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            int reg = (modrm >> 3) & 7;
            ushort a = ReadRm16(rm), b = GetReg16(reg);
            WriteRm16(rm, b);
            SetReg16(reg, a);
            _extraCyclesThisStep += (rm.IsMemory ? 5 : 3) - addressCycles;
        });
        // XCHG eCX/eDX/.../eDI,eAX (0x91-0x97); reg=0 (0x90) naturally becomes NOP (AX<->AX)
        Opcodes.Register(0xF8, (byte)0x90, opcode =>
        {
            int reg = opcode & 7;
            ushort a = _state.AX, b = GetReg16(reg);
            _state.AX = b;
            SetReg16(reg, a);
        });

        Opcodes.Register(0xFF, (byte)0x84, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; SetLogicFlags(ReadRm8(rm) & GetReg8((modrm >> 3) & 7), false); _extraCyclesThisStep += (rm.IsMemory ? 6 : 2) - ea; }); // TEST Gb,Eb
        Opcodes.Register(0xFF, (byte)0x85, opcode => { byte modrm = ReadModRm8(); int before = _extraCyclesThisStep; var rm = DecodeRm(modrm); int ea = _extraCyclesThisStep - before; SetLogicFlags(ReadRm16(rm) & GetReg16((modrm >> 3) & 7), true); _extraCyclesThisStep += (rm.IsMemory ? 6 : 2) - ea; }); // TEST Gv,Ev
        Opcodes.Register(0xFF, (byte)0xA8, opcode => SetLogicFlags(_state.AL & ReadImm8(), false)); // TEST AL,Ib
        Opcodes.Register(0xFF, (byte)0xA9, opcode => SetLogicFlags(_state.AX & ReadImm16(), true)); // TEST eAX,Iv

        Opcodes.Register(0xFF, (byte)0xC4, opcode => // LES Gv,Mp — memory-only by definition
        {
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            if (!rm.IsMemory) { RaiseUndefinedOpcode(); return; }
            ushort off = ReadRm16(rm);
            ushort seg = ReadMem16(rm.Segment, unchecked((ushort)(rm.Offset + 2)), rm.SegmentRegister);
            SetSegReg(0, seg);
            SetReg16((modrm >> 3) & 7, off);
            _extraCyclesThisStep += 7 - addressCycles;
        });
        Opcodes.Register(0xFF, (byte)0xC5, opcode => // LDS Gv,Mp
        {
            byte modrm = ReadModRm8();
            int cyclesBeforeAddress = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
            if (!rm.IsMemory) { RaiseUndefinedOpcode(); return; }
            ushort off = ReadRm16(rm);
            ushort seg = ReadMem16(rm.Segment, unchecked((ushort)(rm.Offset + 2)), rm.SegmentRegister);
            SetSegReg(3, seg);
            SetReg16((modrm >> 3) & 7, off);
            _extraCyclesThisStep += 7 - addressCycles;
        });

        Opcodes.Register(0xFF, (byte)0xC6, opcode =>
        {
            byte modrm = ReadModRm8();
            if (((modrm >> 3) & 7) != 0) { RaiseUndefinedOpcode(); return; }
            int before = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - before;
            WriteRm8(rm, ReadImm8());
            _extraCyclesThisStep += (rm.IsMemory ? 3 : 2) - addressCycles;
        }); // MOV Eb,Ib
        Opcodes.Register(0xFF, (byte)0xC7, opcode =>
        {
            byte modrm = ReadModRm8();
            if (((modrm >> 3) & 7) != 0) { RaiseUndefinedOpcode(); return; }
            int before = _extraCyclesThisStep;
            var rm = DecodeRm(modrm);
            int addressCycles = _extraCyclesThisStep - before;
            WriteRm16(rm, ReadImm16());
            _extraCyclesThisStep += (rm.IsMemory ? 3 : 2) - addressCycles;
        }); // MOV Ev,Iv

        Opcodes.Register(0xF8, (byte)0xB0, opcode => SetReg8(opcode & 7, ReadImm8())); // MOV reg8,Ib
        Opcodes.Register(0xF8, (byte)0xB8, opcode => SetReg16(opcode & 7, ReadImm16())); // MOV reg16,Iv

        // MOV AL/AX <-> [Ob]/[Ov] — direct address, DS-default, overridable
        Opcodes.Register(0xFF, (byte)0xA0, opcode => { ushort addr = ReadImm16(); _state.AL = ReadMem8(_segmentOverride ?? _state.DS, addr, segmentRegister: _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister); });
        Opcodes.Register(0xFF, (byte)0xA1, opcode => { ushort addr = ReadImm16(); _state.AX = ReadMem16(_segmentOverride ?? _state.DS, addr, _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister); });
        Opcodes.Register(0xFF, (byte)0xA2, opcode => { ushort addr = ReadImm16(); WriteMem8(_segmentOverride ?? _state.DS, addr, _state.AL, segmentRegister: _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister); });
        Opcodes.Register(0xFF, (byte)0xA3, opcode => { ushort addr = ReadImm16(); WriteMem16(_segmentOverride ?? _state.DS, addr, _state.AX, segmentRegister: _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister); });

        Opcodes.Register(0xFF, (byte)0x98, opcode => _state.AX = (ushort)(sbyte)_state.AL); // CBW
        Opcodes.Register(0xFF, (byte)0x99, opcode => _state.DX = (_state.AX & 0x8000) != 0 ? (ushort)0xFFFF : (ushort)0x0000); // CWD

        // WAIT — gates on the injected coprocessor's Busy when one is present; stays a genuine
        // no-op when absent (today's behavior). Intel8087Cpu computes synchronously (no real
        // concurrency in this emulator), so Busy is always false by the time WAIT could observe
        // it — the gate is here for interface-shape completeness with real hardware's WAIT/BUSY
        // polling, not because this emulator needs it to actually block. See
        // docs/intel-8087/02-esc-interface.md.
        Opcodes.Register(0xFF, (byte)0x9B, opcode => { if (_coprocessor is not null) _extraCyclesThisStep += _coprocessor.DrainBusyCycles(); }); // WAIT: czeka na koniec obliczeń 8087
        Opcodes.Register(0xFF, (byte)0x9C, opcode => Push16(_state.Flags)); // PUSHF
        Opcodes.Register(0xFF, (byte)0x9D, opcode =>
        {
            ushort flags = Pop16();
            if (!_state.ProtectedModeEnabled) flags = (ushort)((flags & 0x8FFF) | (_state.Flags & 0x7000));
            _state.Flags = flags;
            _suppressSingleStep = true;
        }); // POPF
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
        });

        Opcodes.Register(0xFF, (byte)0xD6, opcode => _state.AL = _state.CF ? (byte)0xFF : (byte)0); // SALC (Harris 80C286 behavior)
        Opcodes.Register(0xFF, (byte)0xD7, opcode => _state.AL = ReadMem8(_segmentOverride ?? _state.DS, (ushort)(_state.BX + _state.AL), segmentRegister: _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister)); // XLAT

        Opcodes.Register(0xF8, (byte)0x40, opcode => SetReg16(opcode & 7, Inc16(GetReg16(opcode & 7)))); // INC reg16
        Opcodes.Register(0xF8, (byte)0x48, opcode => SetReg16(opcode & 7, Dec16(GetReg16(opcode & 7)))); // DEC reg16
        Opcodes.Register(0xF8, (byte)0x50, opcode => // PUSH reg16 — reg=4 (SP) needs PushSp's special ordering
        {
            int reg = opcode & 7;
            if (reg == 4) PushSp();
            else Push16(GetReg16(reg));
        });
        Opcodes.Register(0xF8, (byte)0x58, opcode => SetReg16(opcode & 7, Pop16())); // POP reg16

        Opcodes.Register(0xFF, (byte)0xE4, opcode => { if (CheckIoPrivilege()) _state.AL = _ports.ReadByte(ReadImm8()); }); // IN AL,Ib
        Opcodes.Register(0xFF, (byte)0xE5, opcode => { if (CheckIoPrivilege()) _state.AX = _ports.ReadWord(ReadImm8()); }); // IN eAX,Ib
        Opcodes.Register(0xFF, (byte)0xE6, opcode => { if (CheckIoPrivilege()) _ports.WriteByte(ReadImm8(), _state.AL); }); // OUT Ib,AL
        Opcodes.Register(0xFF, (byte)0xE7, opcode => { if (CheckIoPrivilege()) _ports.WriteWord(ReadImm8(), _state.AX); }); // OUT Ib,eAX
        Opcodes.Register(0xFF, (byte)0xEC, opcode => { if (CheckIoPrivilege()) _state.AL = _ports.ReadByte(_state.DX); }); // IN AL,DX
        Opcodes.Register(0xFF, (byte)0xED, opcode => { if (CheckIoPrivilege()) _state.AX = _ports.ReadWord(_state.DX); }); // IN eAX,DX
        Opcodes.Register(0xFF, (byte)0xEE, opcode => { if (CheckIoPrivilege()) _ports.WriteByte(_state.DX, _state.AL); }); // OUT DX,AL
        Opcodes.Register(0xFF, (byte)0xEF, opcode => { if (CheckIoPrivilege()) _ports.WriteWord(_state.DX, _state.AX); }); // OUT DX,eAX
    }

    // --- GRP1-GRP5: ModR/M's reg field as a second dispatch layer — see docs/emulation/archive/tasks/E24-cpu-80286.md ---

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

    private void ExecuteGrp1(bool word, bool byteImmediate)
    {
        byte modrm = ReadModRm8();
        int aluOp = (modrm >> 3) & 7;
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        if (word)
        {
            ushort dest = ReadRm16(rm);
            ushort src = byteImmediate ? (ushort)(short)(sbyte)ReadImm8() : ReadImm16();
            ushort result = ComputeAlu16(aluOp, dest, src);
            if (aluOp != 7) WriteRm16(rm, result);
        }
        else
        {
            byte dest = ReadRm8(rm);
            byte src = ReadImm8();
            byte result = ComputeAlu8(aluOp, dest, src);
            if (aluOp != 7) WriteRm8(rm, result);
        }

        _extraCyclesThisStep += (rm.IsMemory ? 7 : 3) - addressCycles;
    }

    private void ExecuteGrp2(bool word, bool useCl, bool immediateCount = false)
    {
        byte modrm = ReadModRm8();
        int op = (modrm >> 3) & 7;
        int extraCyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - extraCyclesBeforeAddress;
        int count = immediateCount ? ReadImm8() : useCl ? _state.CL : 1;
        count &= 0x1F;
        if (op == 6) op = 4; // Harris 80C286 aliases the undocumented /6 encoding to SHL.
        int cycleTableBase = immediateCount ? 8 : 0;
        int targetCycles = useCl || immediateCount
            ? (rm.IsMemory ? 8 : 5) + count
            : rm.IsMemory ? 7 : 2;
        _extraCyclesThisStep += targetCycles - addressCycles - cycleTableBase;
        if (word) WriteRm16(rm, ExecuteShift16(op, ReadRm16(rm), count));
        else WriteRm8(rm, ExecuteShift8(op, ReadRm8(rm), count));
    }

    /// <summary>
    /// GRP3 sub-opcode timing in the default mode follows the Intel 80286 programmer's reference
    /// manual. The manual's memory values are totals, so the effective-address estimate added by
    /// <see cref="DecodeRm"/> is removed from the operation portion. Exact timing keeps its bus trace.
    /// </summary>
    private void ExecuteGrp3(bool word)
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        if (reg == 1) reg = 0; // Harris 80C286 aliases the undocumented /1 encoding to TEST /0.
        int extraCyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm, scheduleMemoryRead: _exactTimingEnabled && (modrm >> 6) != 3);
        int addressCycles = _extraCyclesThisStep - extraCyclesBeforeAddress;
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
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 6);
                    break;
                } // TEST
                case 2:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm16(rm, Not16(v), deferT4: _exactTimingEnabled && mem);
                    if (_exactTimingEnabled) _extraCyclesThisStep += mem ? 16 : 3;
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 7);
                    break;
                case 3:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm16(rm, Neg16(v), deferT4: _exactTimingEnabled && mem);
                    if (_exactTimingEnabled) _extraCyclesThisStep += mem ? 16 : 3;
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 7);
                    break;
                // The +6 memory-operand premium is added after the operation; EA is tracked by DecodeRm.
                case 4:
                {
                    ushort accumulator = _state.AX;
                    Mul16(v);
                    if (_exactTimingEnabled)
                        AddGrp3ExecutionCycles(118 + BitOperations.PopCount((uint)accumulator) - (_state.DX != 0 ? 1 : 0), mem);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 21, memoryCycles: 24);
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
                        var signFlag = (accumulator < 0) ^ (source < 0);
                        cycles += BitOperations.PopCount((uint)Math.Abs((int)accumulator))
                            + (accumulator < 0 ? 2 : 0) - (source < 0 ? 1 : 0)
                            + (signFlag ? 12 : 0) - (_state.CF ? 1 : 0)
                            - (signFlag && source == short.MinValue ? 1 : 0);
                    }
                    if (_exactTimingEnabled) AddGrp3ExecutionCycles(cycles, mem);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 21, memoryCycles: 24);
                    break;
                }
                case 6:
                {
                    var highHalf = (uint)_state.DX;
                    var lowHalf = (uint)_state.AX;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Div16(v);
                    if (_exactTimingEnabled)
                        CompleteGrp3ExecutionCycles(UnsignedDivideCycles(highHalf, lowHalf, v, 16), mem, operationStartTState, extraCyclesAtOperationStart);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 22, memoryCycles: 25);
                    break;
                }
                case 7:
                {
                    var dividend = (int)(((uint)_state.DX << 16) | _state.AX);
                    var divisor = (short)v;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Idiv16(v);
                    if (_exactTimingEnabled)
                        CompleteGrp3ExecutionCycles(SignedDivideCycles(dividend, divisor, 16, repeatPrefix: false), mem, operationStartTState, extraCyclesAtOperationStart);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 25, memoryCycles: 28);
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
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 6);
                    break;
                }
                case 2:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm8(rm, Not8(v), deferT4: _exactTimingEnabled && mem);
                    if (_exactTimingEnabled) _extraCyclesThisStep += mem ? 16 : 3;
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 7);
                    break;
                case 3:
                    if (_exactTimingEnabled && mem)
                    {
                        AdvancePrefetchCycles(6);
                        _exactStepCyclesFollowTrace = true;
                    }
                    WriteRm8(rm, Neg8(v), deferT4: _exactTimingEnabled && mem);
                    if (_exactTimingEnabled) _extraCyclesThisStep += mem ? 16 : 3;
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 2, memoryCycles: 7);
                    break;
                case 4:
                {
                    byte accumulator = _state.AL;
                    Mul8(v);
                    if (_exactTimingEnabled)
                        AddGrp3ExecutionCycles(70 + BitOperations.PopCount((uint)accumulator) - (_state.AH != 0 ? 1 : 0), mem);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 13, memoryCycles: 16);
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
                        var signFlag = (accumulator < 0) ^ (source < 0);
                        cycles += BitOperations.PopCount((uint)Math.Abs((int)accumulator))
                            + (accumulator < 0 ? 2 : 0) - (source < 0 ? 1 : 0)
                            + (signFlag ? 12 : 0) - (_state.CF ? 1 : 0)
                            - (signFlag && source == sbyte.MinValue ? 1 : 0);
                    }
                    if (_exactTimingEnabled) AddGrp3ExecutionCycles(cycles, mem);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 13, memoryCycles: 16);
                    break;
                }
                case 6:
                {
                    var highHalf = (uint)_state.AH;
                    var lowHalf = (uint)_state.AL;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Div8(v);
                    if (_exactTimingEnabled)
                        CompleteGrp3ExecutionCycles(UnsignedDivideCycles(highHalf, lowHalf, v, 8), mem, operationStartTState, extraCyclesAtOperationStart);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 14, memoryCycles: 17);
                    break;
                }
                case 7:
                {
                    var dividend = (short)_state.AX;
                    var divisor = (sbyte)v;
                    var operationStartTState = _stepTraceTState;
                    var extraCyclesAtOperationStart = _extraCyclesThisStep;
                    Idiv8(v);
                    if (_exactTimingEnabled)
                        CompleteGrp3ExecutionCycles(SignedDivideCycles(dividend, divisor, 8, repeatPrefix: false), mem, operationStartTState, extraCyclesAtOperationStart);
                    else AddGrp3BaseCycles(mem, addressCycles, registerCycles: 17, memoryCycles: 20);
                    break;
                }
            }
        }

    }

    private void AddGrp3BaseCycles(bool memoryOperand, int addressCycles, int registerCycles, int memoryCycles)
    {
        _extraCyclesThisStep += memoryOperand ? memoryCycles - addressCycles : registerCycles;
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

    private void ExecuteGrp4()
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        byte v = ReadRm8(rm);
        if (reg == 0) WriteRm8(rm, Inc8(v));
        else if (reg == 1) WriteRm8(rm, Dec8(v));
        else { RaiseUndefinedOpcode(); return; }
        _extraCyclesThisStep += (rm.IsMemory ? 7 : 2) - addressCycles;
    }

    private void ExecuteGrp5()
    {
        byte modrm = ReadModRm8();
        int reg = (modrm >> 3) & 7;
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        bool mem = rm.IsMemory;
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        switch (reg)
        {
            case 0: WriteRm16(rm, Inc16(ReadRm16(rm))); _extraCyclesThisStep += (mem ? 7 : 2) - addressCycles; break;
            case 1: WriteRm16(rm, Dec16(ReadRm16(rm))); _extraCyclesThisStep += (mem ? 7 : 2) - addressCycles; break;
            case 2: { ushort target = ReadRm16(rm); Push16(_state.IP); _state.IP = target; FlushPrefetchQueue(); _extraCyclesThisStep += (mem ? 11 : 7) - addressCycles; break; } // CALL near indirect
            case 3: // CALL far indirect (Mp — memory only)
                {
                    if (!mem) { RaiseUndefinedOpcode(); return; }
                    ushort newIp = ReadRm16(rm);
                    ushort newCs = ReadMem16(rm.Segment, unchecked((ushort)(rm.Offset + 2)), rm.SegmentRegister);
                    ushort returnCs = _state.CS;
                    ushort returnIp = _state.IP;
                    if (_state.ProtectedModeEnabled)
                    {
                        if (!TryValidateProtectedCodeSegment(newCs, newIp, out var descriptor, out _, out byte vector, out ushort errorCode))
                        {
                            ServiceProtectedFault(vector, errorCode);
                            return;
                        }
                        Push16(returnCs);
                        Push16(returnIp);
                        InstallProtectedCodeSegment(newCs, newIp, descriptor);
                    }
                    else
                    {
                        Push16(returnCs);
                        Push16(returnIp);
                        _state.IP = newIp;
                        SetSegmentSelector(1, newCs, RealModeSegmentCache(1, newCs));
                        FlushPrefetchQueue();
                    }
                    _extraCyclesThisStep += 29 - addressCycles;
                    break;
                }

            case 4: _state.IP = ReadRm16(rm); FlushPrefetchQueue(); _extraCyclesThisStep += (mem ? 11 : 7) - addressCycles; break; // JMP near indirect
            case 5: // JMP far indirect (Mp)
                {
                    if (!mem) { RaiseUndefinedOpcode(); return; }
                    ushort newIp = ReadRm16(rm);
                    ushort newCs = ReadMem16(rm.Segment, unchecked((ushort)(rm.Offset + 2)), rm.SegmentRegister);
                    if (_state.ProtectedModeEnabled) LoadProtectedCodeSegment(newCs, newIp);
                    else
                    {
                        _state.IP = newIp;
                        SetSegmentSelector(1, newCs, RealModeSegmentCache(1, newCs));
                        FlushPrefetchQueue();
                    }
                    _extraCyclesThisStep += 26 - addressCycles;
                    break;
                }

            case 6: // PUSH r/m (SP pushed after decrement)
                if (!rm.IsMemory && rm.Register == 4) PushSp(); else Push16(ReadRm16(rm));
                _extraCyclesThisStep += (mem ? 5 : 3) - addressCycles;
                break;
            default: RaiseUndefinedOpcode(); break;
        }
    }
}
