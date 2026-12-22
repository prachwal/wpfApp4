using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Control transfer, processor control and ESC.</summary>
public sealed partial class Cpu80286
{
    // --- control transfer: JMP/CALL/RET (near+far), Jcc, LOOP family, INT/INTO/IRET ---

    private void RegisterControlTransfer()
    {
        Opcodes.Register(0xFF, (byte)0xE9, opcode => { short rel = (short)ReadImm16(); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); }); // JMP near
        Opcodes.Register(0xFF, (byte)0xEB, opcode => { sbyte rel = (sbyte)ReadImm8(); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); }); // JMP short
        Opcodes.Register(0xFF, (byte)0xEA, opcode =>
        {
            ushort off = ReadImm16();
            ushort seg = ReadImm16();
            if (_state.ProtectedModeEnabled) TransferProtectedFar(seg, off, isCall: false);
            else { _state.IP = off; SetSegmentSelector(1, seg, RealModeSegmentCache(1, seg)); FlushPrefetchQueue(); }
        }); // JMP far (Ap)

        // Jcc base cost: 3 clocks not taken, 7 taken. Intel's variable next-instruction fetch penalty is separate.
        Opcodes.Register(0xF0, (byte)0x70, opcode =>
        {
            sbyte rel = (sbyte)ReadImm8();
            if (EvalCond(opcode & 0xF)) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 4; }
        });

        Opcodes.Register(0xFF, (byte)0xE8, opcode => { short rel = (short)ReadImm16(); Push16(_state.IP); _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); }); // CALL near
        Opcodes.Register(0xFF, (byte)0x9A, opcode => // CALL far (Ap)
        {
            ushort newIp = ReadImm16();
            ushort newCs = ReadImm16();
            ushort returnIp = _state.IP;
            ushort returnCs = _state.CS;
            if (_state.ProtectedModeEnabled)
            {
                TransferProtectedFar(newCs, newIp, isCall: true, returnCs, returnIp);
            }
            else
            {
                Push16(returnCs);
                Push16(returnIp);
                _state.IP = newIp;
                SetSegmentSelector(1, newCs, RealModeSegmentCache(1, newCs));
                FlushPrefetchQueue();
            }
        });

        Opcodes.Register(0xFF, (byte)0xC2, opcode => { ushort imm = ReadImm16(); _state.IP = Pop16(); _state.SP = (ushort)(_state.SP + imm); FlushPrefetchQueue(); }); // RET Iw
        Opcodes.Register(0xFF, (byte)0xC3, opcode => { _state.IP = Pop16(); FlushPrefetchQueue(); }); // RET
        Opcodes.Register(0xFF, (byte)0xCA, opcode => ReturnFar(ReadImm16())); // RETF Iw
        Opcodes.Register(0xFF, (byte)0xCB, opcode => ReturnFar(0)); // RETF

        // Intel 80286 B-70: 4 clocks not taken, 8 taken.
        Opcodes.Register(0xFF, (byte)0xE0, opcode => { sbyte rel = (sbyte)ReadImm8(); _state.CX--; if (_state.CX != 0 && !_state.ZF) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 4; } }); // LOOPNZ/LOOPNE
        Opcodes.Register(0xFF, (byte)0xE1, opcode => { sbyte rel = (sbyte)ReadImm8(); _state.CX--; if (_state.CX != 0 && _state.ZF) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 4; } }); // LOOPZ/LOOPE
        Opcodes.Register(0xFF, (byte)0xE2, opcode => { sbyte rel = (sbyte)ReadImm8(); _state.CX--; if (_state.CX != 0) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 4; } }); // LOOP
        Opcodes.Register(0xFF, (byte)0xE3, opcode => { sbyte rel = (sbyte)ReadImm8(); if (_state.CX == 0) { _state.IP = (ushort)(_state.IP + rel); FlushPrefetchQueue(); _extraCyclesThisStep += 4; } }); // JCXZ

        Opcodes.Register(0xFF, (byte)0xCC, opcode => ServiceInterrupt(3, software: true)); // INT 3
        Opcodes.Register(0xFF, (byte)0xCD, opcode => ServiceInterrupt(ReadImm8(), software: true)); // INT Ib
        Opcodes.Register(0xFF, (byte)0xCE, opcode =>
        {
            if (!_state.OF) return;
            ServiceInterrupt(4, software: true);
            _extraCyclesThisStep += 21; // 24 taken, 3 not taken
        }); // INTO
        Opcodes.Register(0xFF, (byte)0xCF, opcode => ReturnFromInterrupt()); // IRET
    }

    private void TransferProtectedFar(ushort selector, ushort offset, bool isCall, ushort returnCs = 0, ushort returnIp = 0)
    {
        ushort selectorError = (ushort)(selector & 0xFFFC);
        if (!TryReadDescriptor(selector, out var descriptor, out uint descriptorAddress))
        {
            ServiceProtectedFault(13, selectorError);
            return;
        }

        byte access = descriptor.AccessRights;
        if ((access & 0x10) == 0)
        {
            byte systemType = (byte)(access & 0x0F);
            if (systemType == 5)
            {
                if (Math.Max(CurrentPrivilegeLevel, selector & 3) > ((access >> 5) & 3))
                {
                    ServiceProtectedFault(13, selectorError);
                    return;
                }
                if ((access & 0x80) == 0)
                {
                    ServiceProtectedFault(11, selectorError);
                    return;
                }
                SwitchTask((ushort)descriptor.Base, nested: isCall);
                return;
            }
            if (systemType == 1)
            {
                if (Math.Max(CurrentPrivilegeLevel, selector & 3) > ((access >> 5) & 3))
                {
                    ServiceProtectedFault(13, selectorError);
                    return;
                }
                SwitchTask(selector, nested: isCall);
                return;
            }
            if (systemType != 4)
            {
                ServiceProtectedFault(13, selectorError);
                return;
            }
        }
        if ((access & 0x10) != 0)
        {
            if (!TryValidateProtectedCodeSegment(selector, offset, out var code, out _, out byte vector, out ushort errorCode))
            {
                ServiceProtectedFault(vector, errorCode);
                return;
            }
            if (isCall) { Push16(returnCs); Push16(returnIp); }
            InstallProtectedCodeSegment(selector, offset, code);
            return;
        }

        if ((access & 0x0F) != 0x04 || Math.Max(CurrentPrivilegeLevel, selector & 3) > ((access >> 5) & 3))
        {
            ServiceProtectedFault(13, selectorError);
            return;
        }
        if ((access & 0x80) == 0)
        {
            ServiceProtectedFault(11, selectorError);
            return;
        }

        ushort targetSelector = (ushort)descriptor.Base;
        ushort targetOffset = descriptor.Limit;
        int parameterCount = (int)((descriptor.Base >> 16) & 0x1F);
        if (!TryReadDescriptor(targetSelector, out var targetCode, out uint targetCodeAddress))
        {
            ServiceProtectedFault(13, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        byte targetAccess = targetCode.AccessRights;
        int targetDpl = (targetAccess >> 5) & 3;
        bool conforming = (targetAccess & 0x1C) == 0x1C;
        if ((targetAccess & 0x18) != 0x18 || targetDpl > CurrentPrivilegeLevel ||
            (conforming && targetDpl > CurrentPrivilegeLevel))
        {
            ServiceProtectedFault(13, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        if ((targetAccess & 0x80) == 0)
        {
            ServiceProtectedFault(11, (ushort)(targetSelector & 0xFFFC));
            return;
        }
        if (targetOffset > targetCode.Limit)
        {
            ServiceProtectedFault(13, 0);
            return;
        }

        int newCpl = conforming ? CurrentPrivilegeLevel : targetDpl;
        if (!isCall && newCpl != CurrentPrivilegeLevel)
        {
            ServiceProtectedFault(13, selectorError);
            return;
        }
        ushort oldSs = _state.SS;
        ushort oldSp = _state.SP;
        ushort newSs = oldSs;
        ushort newSp = oldSp;
        Cpu80286SegmentCache stack = _state.SsCache;
        if (isCall && newCpl < CurrentPrivilegeLevel)
        {
            if (!_state.TrCache.Valid || _state.TrCache.Limit < newCpl * 4 + 3)
            {
                ServiceProtectedFault(10, (ushort)(_state.TrSelector & 0xFFFC));
                return;
            }
            uint tss = _state.TrCache.Base;
            newSp = (ushort)(_bus.Read(tss + (uint)(newCpl * 4 + 2)) | (_bus.Read(tss + (uint)(newCpl * 4 + 3)) << 8));
            newSs = (ushort)(_bus.Read(tss + (uint)(newCpl * 4 + 4)) | (_bus.Read(tss + (uint)(newCpl * 4 + 5)) << 8));
            if ((newSs & 0xFFFC) == 0 || !TryReadDescriptor(newSs, out stack, out uint stackAddress))
            {
                ServiceProtectedFault(10, (ushort)(newSs & 0xFFFC));
                return;
            }
            byte stackAccess = stack.AccessRights;
            if ((newSs & 3) != newCpl || ((stackAccess >> 5) & 3) != newCpl ||
                (stackAccess & 0x1A) != 0x12)
            {
                ServiceProtectedFault(10, (ushort)(newSs & 0xFFFC));
                return;
            }
            if ((stackAccess & 0x80) == 0)
            {
                ServiceProtectedFault(12, (ushort)(newSs & 0xFFFC));
                return;
            }
            if ((stackAccess & 1) == 0)
            {
                stackAccess |= 1;
                _bus.Write((stackAddress + 5) & 0x00FF_FFFF, stackAccess);
                stack = stack with { AccessRights = stackAccess };
            }
            uint frameSize = (uint)(parameterCount * 2 + 8);
            if (newSp < frameSize || (uint)newSp + frameSize > stack.Limit + 1u)
            {
                ServiceProtectedFault(12, 0);
                return;
            }

            Span<ushort> parameters = stackalloc ushort[31];
            for (int i = 0; i < parameterCount; i++)
            {
                uint parameterOffset = (uint)oldSp + (uint)(i * 2);
                uint address = (_state.SsCache.Base + parameterOffset) & 0x00FF_FFFF;
                if (parameterOffset + 1 > _state.SsCache.Limit)
                {
                    ServiceProtectedFault(12, 0);
                    return;
                }
                parameters[i] = (ushort)(_bus.Read(address) | (_bus.Read((address + 1) & 0x00FF_FFFF) << 8));
            }
            _state.SS = newSs;
            _state.SsCache = stack with { Selector = newSs };
            _state.SP = newSp;
            Push16(oldSs);
            Push16(oldSp);
            for (int i = parameterCount - 1; i >= 0; i--) Push16(parameters[i]);
        }

        if ((targetAccess & 1) == 0)
        {
            targetAccess |= 1;
            _bus.Write((targetCodeAddress + 5) & 0x00FF_FFFF, targetAccess);
            targetCode = targetCode with { AccessRights = targetAccess };
        }
        if (isCall) { Push16(returnCs); Push16(returnIp); }
        _state.CS = (ushort)((targetSelector & 0xFFFC) | newCpl);
        _state.ProtectedModeEntryPending = false;
        _state.CsCache = targetCode with { Selector = _state.CS };
        _state.IP = targetOffset;
        FlushPrefetchQueue();
    }

    private void ReturnFromInterrupt()
    {
        if (!_state.ProtectedModeEnabled)
        {
            ushort oldFlags = _state.Flags;
            _state.IP = Pop16();
            var csReal = Pop16();
            SetSegmentSelector(1, csReal, RealModeSegmentCache(1, csReal));
            ushort flags = Pop16();
            _state.Flags = (ushort)((flags & 0x8FFF) | (oldFlags & 0x7000));
            _suppressSingleStep = true;
            FlushPrefetchQueue();
            return;
        }

        if (_state.NT)
        {
            if (!_state.TrCache.Valid || _state.TrCache.Limit < 1)
            {
                ServiceProtectedFault(10, (ushort)(_state.TrSelector & 0xFFFC));
                return;
            }
            ushort backlink = (ushort)(_bus.Read(_state.TrCache.Base) |
                (_bus.Read((_state.TrCache.Base + 1) & 0x00FF_FFFF) << 8));
            SwitchTask(backlink, nested: false, returning: true);
            _suppressSingleStep = true;
            FlushPrefetchQueue();
            return;
        }

        ushort originalSp = _state.SP;
        ushort targetIp = Pop16();
        ushort targetCs = Pop16();
        ushort targetFlags = Pop16();
        int cpl = CurrentPrivilegeLevel;
        int returnCpl = targetCs & 3;
        if (returnCpl < cpl)
        {
            _state.SP = originalSp;
            ServiceProtectedFault(13, (ushort)(targetCs & 0xFFFC));
            return;
        }

        if (returnCpl > cpl)
        {
            ReturnFromInterruptToOuterLevel(originalSp, targetIp, targetCs, targetFlags, returnCpl, cpl);
            return;
        }

        if (!TryValidateProtectedCodeSegment(targetCs, targetIp, out var code, out _, out byte vector, out ushort errorCode))
        {
            _state.SP = originalSp;
            ServiceProtectedFault(vector, errorCode);
            return;
        }

        byte iopl = _state.IOPL;
        bool oldIf = _state.IF;
        InstallProtectedCodeSegment(targetCs, targetIp, code);
        _state.Flags = targetFlags;
        if (cpl != 0) _state.IOPL = iopl;
        if (cpl > iopl) _state.IF = oldIf;
        _suppressSingleStep = true;
    }

    private void ReturnFromInterruptToOuterLevel(ushort originalSp, ushort targetIp, ushort targetCs,
        ushort targetFlags, int returnCpl, int currentCpl)
    {
        ushort targetSp = Pop16();
        ushort targetSs = Pop16();
        ushort codeSelectorError = (ushort)(targetCs & 0xFFFC);
        ushort stackSelectorError = (ushort)(targetSs & 0xFFFC);
        byte vector = 13;
        ushort errorCode = codeSelectorError;
        if (!TryReadDescriptor(targetCs, out var code, out uint codeAddress))
            goto invalidReturn;

        byte codeAccess = code.AccessRights;
        byte codeType = (byte)(codeAccess & 0x0F);
        bool conforming = (codeType & 0x0C) == 0x0C;
        int codeDpl = (codeAccess >> 5) & 3;
        if ((codeAccess & 0x18) != 0x18 || (conforming ? codeDpl <= currentCpl : codeDpl != returnCpl))
            goto invalidReturn;
        if ((codeAccess & 0x80) == 0)
        {
            vector = 11;
            goto invalidReturn;
        }
        if (targetIp > code.Limit)
        {
            errorCode = 0;
            goto invalidReturn;
        }

        errorCode = stackSelectorError;
        if ((targetSs & 0xFFFC) == 0 || !TryReadDescriptor(targetSs, out var stack, out uint stackAddress))
            goto invalidReturn;
        byte stackAccess = stack.AccessRights;
        int stackDpl = (stackAccess >> 5) & 3;
        if ((targetSs & 3) != returnCpl || stackDpl != returnCpl || (stackAccess & 0x1A) != 0x12)
            goto invalidReturn;
        if ((stackAccess & 0x80) == 0)
        {
            vector = 12;
            goto invalidReturn;
        }
        if ((uint)targetSp > stack.Limit + 1u)
        {
            vector = 12;
            errorCode = 0;
            goto invalidReturn;
        }

        if ((codeAccess & 1) == 0)
        {
            codeAccess |= 1;
            _bus.Write((codeAddress + 5) & 0x00FF_FFFF, codeAccess);
            code = code with { AccessRights = codeAccess };
        }
        if ((stackAccess & 1) == 0)
        {
            stackAccess |= 1;
            _bus.Write((stackAddress + 5) & 0x00FF_FFFF, stackAccess);
            stack = stack with { AccessRights = stackAccess };
        }

        byte iopl = _state.IOPL;
        bool oldIf = _state.IF;
        _state.CS = (ushort)((targetCs & 0xFFFC) | returnCpl);
        _state.ProtectedModeEntryPending = false;
        _state.CsCache = code with { Selector = _state.CS };
        _state.IP = targetIp;
        _state.SS = targetSs;
        _state.SsCache = stack with { Selector = targetSs };
        _state.SP = targetSp;
        _state.Flags = targetFlags;
        if (currentCpl != 0) _state.IOPL = iopl;
        if (currentCpl > iopl) _state.IF = oldIf;
        if (!VerifySelector(_state.DS, write: false)) SetSegmentSelector(3, 0, default);
        if (!VerifySelector(_state.ES, write: false)) SetSegmentSelector(0, 0, default);
        _suppressSingleStep = true;
        FlushPrefetchQueue();
        return;

    invalidReturn:
        _state.SP = originalSp;
        ServiceProtectedFault(vector, errorCode);
    }

    private void ReturnFar(ushort stackAdjustment)
    {
        ushort originalSp = _state.SP;
        ushort targetIp = Pop16();
        ushort targetCs = Pop16();
        if (_state.ProtectedModeEnabled)
        {
            int currentCpl = CurrentPrivilegeLevel;
            int returnCpl = targetCs & 3;
            if (returnCpl > currentCpl)
            {
                ReturnFarToOuterPrivilege(originalSp, targetIp, targetCs, stackAdjustment, currentCpl, returnCpl);
                return;
            }
            if (!TryValidateProtectedCodeSegment(targetCs, targetIp, out var descriptor, out _, out byte vector, out ushort errorCode))
            {
                _state.SP = originalSp;
                ServiceProtectedFault(vector, errorCode);
                return;
            }
            _state.SP = (ushort)(_state.SP + stackAdjustment);
            InstallProtectedCodeSegment(targetCs, targetIp, descriptor);
            return;
        }

        _state.CS = targetCs;
        _state.CsCache = RealModeSegmentCache(1, targetCs);
        _state.IP = targetIp;
        _state.SP = (ushort)(_state.SP + stackAdjustment);
        FlushPrefetchQueue();
    }

    private void ReturnFarToOuterPrivilege(ushort originalSp, ushort targetIp, ushort targetCs,
        ushort stackAdjustment, int currentCpl, int returnCpl)
    {
        _state.SP = (ushort)(_state.SP + stackAdjustment);
        ushort targetSp = Pop16();
        ushort targetSs = Pop16();
        byte vector = 13;
        ushort errorCode = (ushort)(targetCs & 0xFFFC);
        if (!TryReadDescriptor(targetCs, out var code, out uint codeAddress)) goto invalidReturn;
        byte codeAccess = code.AccessRights;
        byte codeType = (byte)(codeAccess & 0x0F);
        bool conforming = (codeType & 0x0C) == 0x0C;
        int codeDpl = (codeAccess >> 5) & 3;
        if ((codeAccess & 0x18) != 0x18 || (conforming ? codeDpl > currentCpl : codeDpl != returnCpl))
            goto invalidReturn;
        if ((codeAccess & 0x80) == 0) { vector = 11; goto invalidReturn; }
        if (targetIp > code.Limit) { errorCode = 0; goto invalidReturn; }

        errorCode = (ushort)(targetSs & 0xFFFC);
        if ((targetSs & 0xFFFC) == 0 || !TryReadDescriptor(targetSs, out var stack, out uint stackAddress))
            goto invalidReturn;
        byte stackAccess = stack.AccessRights;
        if ((targetSs & 3) != returnCpl || ((stackAccess >> 5) & 3) != returnCpl ||
            (stackAccess & 0x1A) != 0x12)
            goto invalidReturn;
        if ((stackAccess & 0x80) == 0) { vector = 12; goto invalidReturn; }
        uint restoredSp = (uint)targetSp + stackAdjustment;
        if (restoredSp > stack.Limit + 1u) { vector = 12; errorCode = 0; goto invalidReturn; }

        if ((codeAccess & 1) == 0)
        {
            codeAccess |= 1;
            _bus.Write((codeAddress + 5) & 0x00FF_FFFF, codeAccess);
            code = code with { AccessRights = codeAccess };
        }
        if ((stackAccess & 1) == 0)
        {
            stackAccess |= 1;
            _bus.Write((stackAddress + 5) & 0x00FF_FFFF, stackAccess);
            stack = stack with { AccessRights = stackAccess };
        }

        _state.CS = (ushort)((targetCs & 0xFFFC) | returnCpl);
        _state.ProtectedModeEntryPending = false;
        _state.CsCache = code with { Selector = _state.CS };
        _state.IP = targetIp;
        _state.SS = targetSs;
        _state.SsCache = stack with { Selector = targetSs };
        _state.SP = (ushort)restoredSp;
        if (!VerifySelector(_state.DS, write: false)) SetSegmentSelector(3, 0, default);
        if (!VerifySelector(_state.ES, write: false)) SetSegmentSelector(0, 0, default);
        FlushPrefetchQueue();
        return;

    invalidReturn:
        _state.SP = originalSp;
        ServiceProtectedFault(vector, errorCode);
    }

    // --- processor control ---

    private void RegisterProcessorControl()
    {
        Opcodes.Register(0xFF, (byte)0xF4, opcode =>
        {
            if (_state.ProtectedModeEnabled && CurrentPrivilegeLevel != 0)
            {
                ServiceProtectedFault(13, 0);
                return;
            }
            _state.Halted = true;
        }); // HLT
        Opcodes.Register(0xFF, (byte)0xF5, opcode => _state.CF = !_state.CF); // CMC
        Opcodes.Register(0xFF, (byte)0xF8, opcode => _state.CF = false); // CLC
        Opcodes.Register(0xFF, (byte)0xF9, opcode => _state.CF = true); // STC
        Opcodes.Register(0xFF, (byte)0xFA, opcode => { if (CheckIoPrivilege()) _state.IF = false; }); // CLI
        Opcodes.Register(0xFF, (byte)0xFB, opcode => { if (CheckIoPrivilege()) { _state.IF = true; _maskableInterruptShadow = true; } }); // STI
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
                if ((_state.MachineStatusWord & 0x0004) != 0 || (_state.MachineStatusWord & 0x000A) == 0x000A)
                {
                    ServiceFault(7);
                    return;
                }
                if (_coprocessor is not null)
                {
                    _extraCyclesThisStep += _coprocessor.DrainBusyCycles(); // poprzednia instrukcja 8087 musi się skończyć, zanim przyjdzie następna
                    var operand = rm.IsMemory
                        ? new WpfApp4.Emu.Cpu.I8086.RmOperand(rm.Segment, rm.Offset)
                        : new WpfApp4.Emu.Cpu.I8086.RmOperand(rm.Register);
                    try { _coprocessor.Execute(escCaptured, modrm, operand); }
                    catch (NotSupportedException) { } // undefined 8087 encoding (e.g. 287/387 opcodes): ignored like an unknown ESC
                    _extraCyclesThisStep += rm.IsMemory ? 8 : 2; // the 8087 runs concurrently; only the host's bus/decode cost is charged here
                }
                else if (rm.IsMemory)
                {
                    _ = ReadMem16(rm.Segment, rm.Offset, rm.SegmentRegister); // CPU fetches and discards the memory operand
                    _extraCyclesThisStep += 8; // Intel manual: ESC memory is 8 + EA clocks
                }
                else
                {
                    _extraCyclesThisStep += 2; // Intel manual: ESC register is 2 clocks
                }
            });
        }
        Opcodes.Register(0xFF, (byte)0x9B, opcode =>
        {
            if ((_state.MachineStatusWord & 0x000A) == 0x000A)
            {
                ServiceFault(7);
                return;
            }
            if (_coprocessor is not null) _extraCyclesThisStep += _coprocessor.DrainBusyCycles();
        }); // WAIT
    }
}
