using System.Numerics;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>386 extensions. Intel PRM opcode pages and 17.2 bit-string notation are the semantic reference.</summary>
public sealed partial class Cpu80386
{
    private void WriteCr0(uint value)
    {
        var previous = State.CR0;
        uint next;
        if (_is486)
        {
            if ((value & 0x80000001u) == 0x80000000u || (value & 0x60000000u) == 0x20000000u)
                throw new Cpu80386FaultException(13, "Nieprawidłowa kombinacja bitów CR0.");
            next = (value & 0xE005002Fu) | 0x10u;
        }
        else
        {
            next = (value & 0x8000000Fu) | (previous & 0x10u);
        }
        if ((previous & 1) == 0 && (next & 1) != 0) State.ProtectedModeEntryCplZero = true;
        else if ((previous & 1) != 0 && (next & 1) == 0) State.ProtectedModeEntryCplZero = false;
        State.CR0 = next;
        FlushTlb();
    }

    private void ExecuteExtended(ref Cpu80386Decoder decoder)
    {
        var opcode = decoder.Opcode;
        var width = decoder.OperandSize32 ? 32 : 16;
        switch (opcode)
        {
            case >= 0x0FC8 and <= 0x0FCF:
                if (!_is486) throw new Cpu80386FaultException(6, "BSWAP wymaga procesora 80486.");
                ExecuteBswap(opcode);
                return;
            case 0x0FC0 or 0x0FC1:
                if (!_is486) throw new Cpu80386FaultException(6, "XADD wymaga procesora 80486.");
                ExecuteXadd(ref decoder, opcode == 0x0FC0 ? 8 : width);
                return;
            case 0x0FB0 or 0x0FB1:
                if (!_is486) throw new Cpu80386FaultException(6, "CMPXCHG wymaga procesora 80486.");
                ExecuteCmpxchg(ref decoder, opcode == 0x0FB0 ? 8 : width);
                return;
            case 0x0F08 or 0x0F09:
                if (!_is486) throw new Cpu80386FaultException(6, "INVD/WBINVD wymaga procesora 80486.");
                if ((State.CR0 & 1) != 0) RequireRingZero();
                return;
            case 0x0FA2:
                if (!_supportsCpuid) throw new Cpu80386FaultException(6, "CPUID nie jest dostępny dla tego modelu CPU.");
                ExecuteCpuid();
                return;
            case 0x0F00: ExecuteSystemGroup00(ref decoder); return;
            case 0x0F01: ExecuteSystemGroup01(ref decoder); return;
            case 0x0F02: case 0x0F03: ExecuteDescriptorQuery(ref decoder, opcode, width); return;
            case 0x0F06:
                if ((State.CR0 & 1) != 0 && CurrentPrivilegeLevel != 0) throw new Cpu80386FaultException(13, "CLTS wymaga CPL 0.");
                State.CR0 &= ~0x08u; return; // CLTS clears TS; other CR0 bits are unchanged.
            case 0x0FA0: Push(State.FS, width); return;
            case 0x0FA1: LoadSegment(4, (ushort)PopSegment(width)); return;
            case 0x0FA8: Push(State.GS, width); return;
            case 0x0FA9: LoadSegment(5, (ushort)PopSegment(width)); return;
            case 0x0F20 or 0x0F21 or 0x0F22 or 0x0F23 or 0x0F24 or 0x0F26:
            {
                if ((State.CR0 & 1) != 0 && CurrentPrivilegeLevel != 0) throw new Cpu80386FaultException(13, "MOV CR/DR/TR wymaga CPL 0.");
                var operand = decoder.DecodeModRm();
                if (!operand.IsRegister) throw new Cpu80386FaultException(6, "MOV CR/DR/TR wymaga ModR/M mod=11.");
                var index = operand.Reg;
                var fromSpecial = opcode is 0x0F20 or 0x0F21 or 0x0F24;
                uint value;
                if (opcode is 0x0F20 or 0x0F22)
                {
                    if (index is not (0 or 2 or 3)) throw new Cpu80386FaultException(6, "Niedozwolony numer CR.");
                    if (fromSpecial)
                    {
                        value = index switch { 0 => State.CR0, 2 => State.CR2, _ => State.CR3 };
                        WriteRegister(operand.RegisterIndex, 32, value);
                    }
                    else
                    {
                        value = ReadRegister(operand.RegisterIndex, 32);
                        if (index == 0) WriteCr0(value); // ET is determined at reset by the coprocessor pin.
                        else if (index == 2) State.CR2 = value;
                        else { State.CR3 = value; FlushTlb(); }
                    }
                }
                else if (opcode is 0x0F21 or 0x0F23)
                {
                    if (index is not (0 or 1 or 2 or 3 or 6 or 7)) throw new Cpu80386FaultException(6, "Niedozwolony numer DR.");
                    value = index switch { 0 => State.DR0, 1 => State.DR1, 2 => State.DR2, 3 => State.DR3, 6 => State.DR6, _ => State.DR7 };
                    if (!fromSpecial) SetDebugRegister(index, ReadRegister(operand.RegisterIndex, 32));
                    else WriteRegister(operand.RegisterIndex, 32, value);
                }
                else
                {
                    if (index is not (6 or 7) && !(_is486 && index is 3 or 4 or 5))
                        throw new Cpu80386FaultException(6, "Niedozwolony numer TR.");
                    value = index switch { 3 => State.TR3, 4 => State.TR4, 5 => State.TR5, 6 => State.TR6, _ => State.TR7 };
                    if (!fromSpecial)
                    {
                        value = ReadRegister(operand.RegisterIndex, 32);
                        switch (index)
                        {
                            case 3: State.TR3 = value; break; case 4: State.TR4 = value; break;
                            case 5: State.TR5 = value; break; case 6: State.TR6 = value; break;
                            default: State.TR7 = value; break;
                        }
                    }
                    else WriteRegister(operand.RegisterIndex, 32, value);
                }
                return;
            }
            case 0x0FB6 or 0x0FB7 or 0x0FBE or 0x0FBF:
            {
                var operand = decoder.DecodeModRm();
                var sourceWidth = (opcode & 1) == 0 ? 8 : 16;
                var source = ReadOperand(operand, sourceWidth);
                var value = (opcode & 8) == 0 ? source : unchecked((uint)Signed(source, sourceWidth));
                WriteRegister(operand.Reg, width, value);
                return;
            }
            case >= 0x0F90 and <= 0x0F9F:
            {
                var operand = decoder.DecodeModRm();
                WriteOperand(operand, 8, Condition(opcode & 15) ? 1u : 0u);
                return;
            }
            case 0x0FA3 or 0x0FAB or 0x0FB3 or 0x0FBB or 0x0FBA:
            {
                var operand = decoder.DecodeModRm();
                var immediate = opcode == 0x0FBA;
                var operation = immediate ? operand.Reg - 4 : (opcode >> 3) & 3;
                if (operation < 0) throw new Cpu80386FaultException(6, "Zarezerwowane rozszerzenie grupy bitowej /0-/3.");
                var index = immediate ? decoder.ReadByte() : ReadRegister(operand.Reg, width);
                if (!operand.IsRegister && !immediate)
                {
                    // PRM 17.2: signed DIV rounds down. An arithmetic shift implements floor division.
                    // The bit-string displacement is added after ModR/M EA calculation, before segment checks.
                    var displacement = (Signed(index, width) >> (width == 32 ? 5 : 4)) * (width / 8);
                    var offset = unchecked(operand.Offset + (uint)displacement);
                    // Address size also bounds the adjusted bit-string offset, before segment checks.
                    operand = operand with { Offset = decoder.AddressSize32 ? offset : offset & 0xFFFF };
                }
                var mask = 1u << (int)(index & (uint)(width - 1));
                var value = ReadOperand(operand, width);
                if (operation != 0)
                {
                    var result = operation == 1 ? value | mask : operation == 2 ? value & ~mask : value ^ mask;
                    WriteOperand(operand, width, result);
                }
                SetFlag(CarryFlag, (value & mask) != 0);
                return;
            }
            case 0x0FBC or 0x0FBD:
            {
                var operand = decoder.DecodeModRm();
                var source = ReadOperand(operand, width);
                if (source != 0)
                    WriteRegister(operand.Reg, width, (uint)(opcode == 0x0FBC ? BitOperations.TrailingZeroCount(source) : 31 - BitOperations.LeadingZeroCount(source)));
                // For zero input the destination is undefined; this model preserves it. Other flags are undefined.
                SetFlag(ZeroFlag, source == 0);
                return;
            }
            case 0x0FA4 or 0x0FA5 or 0x0FAC or 0x0FAD:
            {
                var operand = decoder.DecodeModRm();
                var count = ((opcode & 1) == 0 ? decoder.ReadByte() : State.CL) & 31;
                var destination = ReadOperand(operand, width);
                var source = ReadRegister(operand.Reg, width); // Capture overlapping operands before writing.
                if (count == 0) return;
                var right = (opcode & 8) != 0;
                uint result;
                bool carry;
                if (!right)
                {
                    result = count <= width
                        ? (destination << count) | (source >> (width - count))
                        : (source << (count - width)) | (destination >> (2 * width - count));
                    carry = count <= width
                        ? ((destination >> (width - count)) & 1) != 0
                        : ((source >> (2 * width - count)) & 1) != 0;
                }
                else
                {
                    result = count <= width
                        ? (destination >> count) | (source << (width - count))
                        : (source >> (count - width)) | (destination << (2 * width - count));
                    carry = count <= width
                        ? ((destination >> (count - 1)) & 1) != 0
                        : ((source >> (count - width - 1)) & 1) != 0;
                }
                result &= WidthMask(width);
                WriteOperand(operand, width, result);
                SetFlag(CarryFlag, carry);
                SetResultFlags(result, width);
                if (count == 1)
                    SetFlag(OverflowFlag, right
                        ? ((destination ^ result) & (1u << (width - 1))) != 0
                        : ((result & (1u << (width - 1))) != 0) ^ carry);
                return;
            }
            case 0x0FAF or 0x69 or 0x6B:
            {
                var operand = decoder.DecodeModRm();
                var multiplier = opcode == 0x6B ? unchecked((uint)(sbyte)decoder.ReadByte())
                    : opcode == 0x69 ? decoder.ReadImmediate() : ReadRegister(operand.Reg, width);
                var source = ReadOperand(operand, width);
                var product = Signed(source, width) * Signed(multiplier, width);
                var result = unchecked((uint)product) & WidthMask(width);
                WriteRegister(operand.Reg, width, result);
                SetFlag(CarryFlag, product != Signed(result, width));
                SetFlag(OverflowFlag, product != Signed(result, width));
                return;
            }
            case 0x98:
                if (width == 32) State.EAX = unchecked((uint)(int)(short)State.AX);
                else State.AX = unchecked((ushort)(short)(sbyte)State.AL);
                return;
            case 0x99:
                if (width == 32) State.EDX = (State.EAX & 0x80000000) != 0 ? uint.MaxValue : 0;
                else State.DX = (State.AX & 0x8000) != 0 ? ushort.MaxValue : (ushort)0;
                return;
            case 0x0FB2 or 0x0FB4 or 0x0FB5:
            {
                var operand = decoder.DecodeModRm();
                if (operand.IsRegister) throw new Cpu80386FaultException(6, "LSS/LFS/LGS wymaga operandu pamięciowego.");
                var wrapsAlignedPointer = ((State.CR0 & 1) == 0 || (State.EFLAGS & 0x20000) != 0)
                    && WrapsRealModeFarPointer(decoder.AddressSize32, operand.Offset, width);
                if (!wrapsAlignedPointer) CheckedAddress(operand.Segment, operand.Offset, width + 16);
                var offset = wrapsAlignedPointer
                    ? ReadWrappedPointer(operand, 0, width)
                    : ReadOperand(operand, width);
                var selector = wrapsAlignedPointer
                    ? ReadWrappedPointer(operand, (uint)(width / 8), 16)
                    : ReadOperand(operand with { Offset = operand.Offset + (uint)(width / 8) }, 16);
                LoadSegment(opcode == 0x0FB2 ? 2 : opcode == 0x0FB4 ? 4 : 5, (ushort)selector);
                WriteRegister(operand.Reg, width, offset);
                if (opcode == 0x0FB2) _setsInterruptShadow = true;
                return;
            }
            default: throw new Cpu80386FaultException(6, $"Nieznany lub zarezerwowany rozkaz 80386 {opcode:X4}.");
        }
    }

    private void SetDebugRegister(int index, uint value)
    {
        switch (index)
        {
            case 0: State.DR0 = value; break; case 1: State.DR1 = value; break;
            case 2: State.DR2 = value; break; case 3: State.DR3 = value; break;
            case 6: State.DR6 = value; break; case 7: State.DR7 = value; break;
        }
    }

    private bool Condition(int condition) => condition switch
    {
        0 => Flag(OverflowFlag), 1 => !Flag(OverflowFlag),
        2 => Flag(CarryFlag), 3 => !Flag(CarryFlag),
        4 => Flag(ZeroFlag), 5 => !Flag(ZeroFlag),
        6 => Flag(CarryFlag) || Flag(ZeroFlag), 7 => !Flag(CarryFlag) && !Flag(ZeroFlag),
        8 => Flag(SignFlag), 9 => !Flag(SignFlag),
        10 => Flag(ParityFlag), 11 => !Flag(ParityFlag),
        12 => Flag(SignFlag) != Flag(OverflowFlag), 13 => Flag(SignFlag) == Flag(OverflowFlag),
        14 => Flag(ZeroFlag) || Flag(SignFlag) != Flag(OverflowFlag),
        _ => !Flag(ZeroFlag) && Flag(SignFlag) == Flag(OverflowFlag)
    };
}
