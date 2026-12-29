using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000;

public partial class Cpu68000
{
    private bool _handlingFault;
    private bool _moveDestinationWrite;
    private bool _suppressTrace;

    internal void RaiseException(int vector)
        => RaiseExceptionFrame(vector, false, 0, false);

    private void RaiseExceptionFrame(int vector, bool groupZero, uint accessAddress, bool write, M68kFunctionCode? accessFunctionCodeOverride = null)
    {
        if (_handlingFault) { _shutdown = true; _halted = true; return; }
        _handlingFault = true;
        _halted = false;
        // Group 0 (bus/address error) and Group 1 instruction faults (illegal, privilege, line-A/F) abort before trace;
        // Group 2 instruction traps (DIV0, CHK, TRAPV, TRAP) still allow a pending trace on entry to the handler.
        if (groupZero || vector is 4 or 8 or 10 or 11) _suppressTrace = true;
        try
        {
            if (groupZero) _exceptionCycles += 50;
            var oldSr = _sr;
            var accessFunctionCode = accessFunctionCodeOverride ?? CurrentDataFunctionCode;
            SetStatusRegister((ushort)(_sr | 0x2000));
            _sr = (ushort)(_sr & ~0x8000); // clear trace while preserving supervisor mode
            if (groupZero && Is68020)
            {
                // Format $A (32 bytes): SR, PC, format/vector offset, internal, SSW, pipe C, pipe B, fault address, internal, internal
                _dataAddress[15] = unchecked(_dataAddress[15] - 32);
                var frame = _dataAddress[15];
                var vectorOffset = (ushort)(vector * 4);
                var isProgram = accessFunctionCode is M68kFunctionCode.UserProgram or M68kFunctionCode.SupervisorProgram;
                var ssw = (ushort)((isProgram ? 0x2000 : 0x0100) | (write ? 0x0000 : 0x0040) | (byte)accessFunctionCode);
                WriteWord(frame, oldSr, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 2, _instructionPc & _addressMask, M68kFunctionCode.SupervisorData);
                WriteWord(frame + 6, (ushort)(0xA000 | vectorOffset), M68kFunctionCode.SupervisorData);
                WriteWord(frame + 8, 0, M68kFunctionCode.SupervisorData);
                WriteWord(frame + 10, ssw, M68kFunctionCode.SupervisorData);
                WriteWord(frame + 12, _irc, M68kFunctionCode.SupervisorData);
                WriteWord(frame + 14, _ird, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 16, accessAddress, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 20, 0, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 24, 0, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 28, 0, M68kFunctionCode.SupervisorData);
            }
            else if (groupZero)
            {
                _dataAddress[15] = unchecked(_dataAddress[15] - 14);
                var frame = _dataAddress[15];
                WriteWord(frame + 8, oldSr, M68kFunctionCode.SupervisorData);
                var immediateOperation = _instructionOpcode & 0x0F00;
                var absoluteAddressOperand = ((_instructionOpcode >> 3) & 7) == 7 && (_instructionOpcode & 7) <= 1;
                var top = _instructionOpcode >> 12;
                var unaryDataOperation = top == 4 && (_instructionOpcode & 0xFF00) is 0x4000 or 0x4200 or 0x4400 or 0x4600 or 0x4A00;
                var chkDataOperation = (_instructionOpcode & 0xF1C0) == 0x4180;
                var absoluteDataOperand = absoluteAddressOperand && (top is 0 or 1 or 2 or 3 or 5 or 8 or 9 or 11 or 12 or 13 || unaryDataOperation || chkDataOperation);
                var stackedPc = _moveDestinationWrite && top is 2 or 3 && ((_instructionOpcode >> 3) & 7) == 7 && (_instructionOpcode & 7) <= 1 && ((_instructionOpcode >> 6) & 7) <= 4
                    ? unchecked(_pc + 2) & 0x00FF_FFFF
                    : _moveDestinationWrite && top is 2 or 3 && ((_instructionOpcode >> 3) & 7) >= 2 && ((_instructionOpcode >> 6) & 7) == 7 && ((_instructionOpcode >> 9) & 7) == 1
                    ? unchecked(_pc - 2) & 0x00FF_FFFF
                    : absoluteDataOperand
                    ? _pc & 0x00FF_FFFF
                    : top == 2 && ((_instructionOpcode >> 3) & 7) == 4 && !_moveDestinationWrite
                        ? unchecked(_instructionPc + 2) & 0x00FF_FFFF
                    : top is 1 or 2 or 3 && ((_instructionOpcode >> 3) & 7) == 4
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : top == 4 && (_instructionOpcode & 0xF1C0) == 0x4180 && ((_instructionOpcode >> 3) & 7) == 4
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : top == 4 && (_instructionOpcode & 0xFF00) is 0x4000 or 0x4200 or 0x4400 or 0x4600 or 0x4A00
                        && ((_instructionOpcode >> 3) & 7) == 4
                        && ((_instructionOpcode >> 6) & 3) == 1
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : (top == 8 && ((_instructionOpcode >> 6) & 7) is 3 or 7 || top == 12 && ((_instructionOpcode >> 6) & 7) is 3 or 7)
                        && ((_instructionOpcode >> 3) & 7) == 4
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : top is 1 or 2 or 3 && ((_instructionOpcode >> 6) & 7) > 1
                        ? _moveDestinationWrite
                            ? (((_instructionOpcode >> 6) & 7) is 5 or 6 || ((_instructionOpcode >> 6) & 7) == 7)
                                ? _pc & 0x00FF_FFFF
                                : unchecked(_pc + 2) & 0x00FF_FFFF
                            : unchecked(_instructionPc + 2) & 0x00FF_FFFF
                    : top == 0 && immediateOperation is 0x0000 or 0x0200 or 0x0400 or 0x0600 or 0x0A00 or 0x0C00
                        ? unchecked(_pc + (((_instructionOpcode >> 3) & 7) == 4 && ((_instructionOpcode >> 6) & 3) == 1 ? 2u : 0u) - (((_instructionOpcode >> 3) & 7) is 5 or 6 ? 2u : 0u)) & 0x00FF_FFFF
                    : top == 14 && ((_instructionOpcode >> 6) & 3) == 3 && (((_instructionOpcode >> 3) & 7) == 4 || ((_instructionOpcode >> 3) & 7) == 7 && (_instructionOpcode & 7) <= 1)
                        ? unchecked(_instructionPc + (((_instructionOpcode & 0x3F) == 0x39) ? 6u : 4u)) & 0x00FF_FFFF
                    : (top is 8 or 9 or 11 or 12 or 13) && ((_instructionOpcode >> 3) & 7) == 4 && ((_instructionOpcode >> 6) & 3) == 1
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : (top is 9 or 11 or 13) && ((_instructionOpcode >> 3) & 7) == 4 && ((_instructionOpcode >> 6) & 7) == 3
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : top == 5 && ((_instructionOpcode >> 3) & 7) == 4 && ((_instructionOpcode >> 6) & 3) == 1
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xF138) is 0x9108 or 0xB108 or 0xD108
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xFB80) == 0x4880
                    ? unchecked(_pc + 2)
                    : (_instructionOpcode & 0xFFC0) == 0x40C0
                        ? unchecked(_pc + (((_instructionOpcode >> 3) & 7) == 4 ? 2u : 0u)
                            - (((_instructionOpcode >> 3) & 7) is 5 or 6 || ((_instructionOpcode >> 3) & 7) == 7 && ((_instructionOpcode & 7) is 2 or 3) ? 2u : 0u)) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xFFC0) is 0x44C0 or 0x46C0
                        ? unchecked(((_instructionOpcode >> 3) & 7) == 4
                            ? _pc + 2
                            : ((_instructionOpcode >> 3) & 7) == 7 && (_instructionOpcode & 7) <= 1
                                ? _pc
                                : _instructionPc + 2) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xF000) is 0x2000 or 0x3000
                        && ((_instructionOpcode >> 6) & 7) == 1
                        && (((_instructionOpcode & 0xF000) == 0x3000 && ((_instructionOpcode >> 3) & 7) == 4)
                            || ((_instructionOpcode >> 3) & 7) == 7 && (_instructionOpcode & 7) <= 1)
                            ? unchecked(_pc + (((_instructionOpcode >> 3) & 7) == 4 ? 2u : 0u)) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xF000) == 0x2000
                        && ((_instructionOpcode >> 3) & 7) == 0
                        && ((_instructionOpcode >> 6) & 7) is 2 or 3 or 4
                        && _pc == ((_instructionPc + 2) & 0x00FF_FFFF)
                            ? unchecked(_pc + 2) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xF0F8) == 0x50C8
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : (_instructionOpcode & 0xFFC0) == 0x4E80
                        ? _exceptionReturnPc
                    : (_instructionOpcode & 0xF000) == 0x6000 && ((_instructionOpcode >> 8) & 15) == 1
                        ? _pc & 0x00FF_FFFF
                    : (_instructionOpcode & 0xFFF8) is >= 0x4E58 and <= 0x4E5F
                        ? unchecked(_instructionPc + 4) & 0x00FF_FFFF
                    : unchecked(_instructionPc + 2) & 0x00FF_FFFF;
                WriteLong(frame + 10, stackedPc, M68kFunctionCode.SupervisorData);
                var predecrementWriteFault = _moveDestinationWrite && (_instructionOpcode >> 12) == 3 && ((_instructionOpcode >> 6) & 7) == 4;
                var stackedInstruction = predecrementWriteFault ? _ird : _instructionOpcode;
                WriteWord(frame + 6, stackedInstruction, M68kFunctionCode.SupervisorData);
                WriteLong(frame + 2, accessAddress, M68kFunctionCode.SupervisorData);
                var readCycle = !write || (_instructionOpcode & 0xFFC0) == 0x40C0;
                var status = (ushort)((stackedInstruction & 0xFFE0) | (readCycle ? 0x10 : 0) | (byte)accessFunctionCode);
                WriteWord(frame, status, M68kFunctionCode.SupervisorData);
            }
            else if (Is68020)
            {
                var stackedPc = vector is 4 or 8 or 10 or 11 ? _instructionPc : _pc;
                var vectorOffset = (ushort)(vector * 4);
                if (vector is 5 or 6 or 7 or 9)
                {
                    // Format $2 (12 bytes): SR, PC, format/vector offset, instruction address
                    _dataAddress[15] = unchecked(_dataAddress[15] - 12);
                    var frame = _dataAddress[15];
                    WriteWord(frame, oldSr, M68kFunctionCode.SupervisorData);
                    WriteLong(frame + 2, stackedPc, M68kFunctionCode.SupervisorData);
                    WriteWord(frame + 6, (ushort)(0x2000 | vectorOffset), M68kFunctionCode.SupervisorData);
                    WriteLong(frame + 8, _instructionPc, M68kFunctionCode.SupervisorData);
                }
                else
                {
                    // Format $0 (8 bytes): SR, PC, format/vector offset
                    _dataAddress[15] = unchecked(_dataAddress[15] - 8);
                    var frame = _dataAddress[15];
                    WriteWord(frame, oldSr, M68kFunctionCode.SupervisorData);
                    WriteLong(frame + 2, stackedPc, M68kFunctionCode.SupervisorData);
                    WriteWord(frame + 6, vectorOffset, M68kFunctionCode.SupervisorData);
                }
            }
            else
            {
                _dataAddress[15] = unchecked(_dataAddress[15] - 4);
                var stackedPc = vector is 4 or 8 or 10 or 11 ? _instructionPc : _pc;
                WriteLong(_dataAddress[15], stackedPc, M68kFunctionCode.SupervisorData);
                _dataAddress[15] = unchecked(_dataAddress[15] - 2);
                WriteWord(_dataAddress[15], oldSr, M68kFunctionCode.SupervisorData);
            }
            SyncStackPointer();
            if (!_shutdown)
            {
                var vectorAddress = Is68020 ? (_vbr + (uint)(vector * 4)) & _addressMask : (uint)(vector * 4);
                _pc = ReadLong(vectorAddress, M68kFunctionCode.SupervisorProgram) & _addressMask;
                _ird = ReadProgramWord(_pc);
                _irc = ReadProgramWord((_pc + 2) & _addressMask);
                _prefetchValid = !_shutdown;
            }
        }
        finally { _handlingFault = false; }
    }

    internal void RaiseAddressError(uint address, bool write, M68kFunctionCode? functionCode = null)
        => RaiseExceptionFrame(3, true, address, write, functionCode);
    internal void RaiseBusError(uint address, bool write, M68kFunctionCode functionCode)
        => RaiseExceptionFrame(2, true, address, write, functionCode);
}
