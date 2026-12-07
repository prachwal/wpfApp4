namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 descriptor-table instructions and selector queries (PRM chapters 5, 6 and 17).</summary>
public sealed partial class Cpu80386
{
    private void ExecuteSystemGroup00(ref Cpu80386Decoder decoder)
    {
        if (!InProtectedModeProper) throw new Cpu80386FaultException(6, "0F00 (SLDT/STR/LLDT/LTR/VERR/VERW) wymaga trybu chronionego; w trybie rzeczywistym i V86 daje #UD.");
        var operand = decoder.DecodeModRm();
        switch (operand.Reg)
        {
            case 0: WriteOperand(operand, 16, State.LdtrSelector); return; // SLDT
            case 1: WriteOperand(operand, 16, State.TrSelector); return; // STR
            case 2:
            case 3:
            {
                RequireRingZero();
                var selector = (ushort)ReadOperand(operand, 16);
                if (operand.Reg == 2) LoadLocalDescriptorTable(selector); else LoadTaskRegister(selector);
                return;
            }
            case 4: case 5:
            {
                var selector = (ushort)ReadOperand(operand, 16);
                SetFlag(ZeroFlag, VerifyDescriptorAccess(selector, operand.Reg == 4));
                return;
            }
            default: throw new Cpu80386FaultException(6, "Zarezerwowane rozszerzenie 0F00.");
        }
    }

    private void ExecuteSystemGroup01(ref Cpu80386Decoder decoder)
    {
        var operand = decoder.DecodeModRm();
        switch (operand.Reg)
        {
            case 0: case 1: StoreDescriptorTable(operand, operand.Reg == 1); return; // SGDT/SIDT
            case 2: case 3:
                if ((State.CR0 & 1) != 0) RequireRingZero();
                LoadDescriptorTable(operand, operand.Reg == 3, decoder.OperandSize32); return; // LGDT/LIDT
            case 4: WriteOperand(operand, decoder.OperandSize32 ? 32 : 16, State.CR0); return; // SMSW
            case 6:
            {
                if ((State.CR0 & 1) != 0) RequireRingZero();
                var lowBits = ReadOperand(operand, 16) & 0x0F;
                if ((State.CR0 & 1) != 0) lowBits |= 1;
                WriteCr0((State.CR0 & ~0x0Fu) | lowBits);
                return; // LMSW
            }
            case 7:
                if (!_is486) throw new Cpu80386FaultException(6, "INVLPG wymaga procesora 80486.");
                if ((State.CR0 & 1) != 0) RequireRingZero();
                if (operand.IsRegister) throw new Cpu80386FaultException(6, "INVLPG wymaga operandu pamięciowego.");
                InvalidateTlbPage(unchecked(SegmentCache(operand.Segment).Base + operand.Offset));
                return;
            default: throw new Cpu80386FaultException(6, "Niedozwolone rozszerzenie 0F01.");
        }
    }

    private void StoreDescriptorTable(Cpu80386RmOperand operand, bool idt)
    {
        if (operand.IsRegister) throw new Cpu80386FaultException(6, "SGDT/SIDT wymaga operandu pamięciowego.");
        var address = CheckedAddress(operand.Segment, operand.Offset, 48, write: true);
        var limit = idt ? State.IdtrLimit : State.GdtrLimit;
        var baseAddress = idt ? State.IdtrBase : State.GdtrBase;
        LinearBus.WriteWord(address, limit);
        LinearBus.WriteDword(address + 2, baseAddress);
    }

    private void LoadDescriptorTable(Cpu80386RmOperand operand, bool idt, bool operandSize32)
    {
        if (operand.IsRegister) throw new Cpu80386FaultException(6, "LGDT/LIDT wymaga operandu pamięciowego.");
        var address = CheckedAddress(operand.Segment, operand.Offset, 48);
        var limit = LinearBus.ReadWord(address);
        var baseAddress = operandSize32
            ? LinearBus.ReadDword(address + 2)
            : LinearBus.ReadWord(address + 2) | ((uint)LinearBus.Read(address + 4) << 16);
        if (idt) { State.IdtrLimit = limit; State.IdtrBase = baseAddress; }
        else { State.GdtrLimit = limit; State.GdtrBase = baseAddress; }
    }

    private void ExecuteDescriptorQuery(ref Cpu80386Decoder decoder, ushort opcode, int width)
    {
        if (!InProtectedModeProper) throw new Cpu80386FaultException(6, "LAR/LSL wymagają trybu chronionego; w trybie rzeczywistym i V86 dają #UD.");
        var operand = decoder.DecodeModRm();
        var selector = (ushort)ReadOperand(operand, 16);
        if (!TryReadDescriptor(selector, out var descriptor, out var type, out _))
        {
            SetFlag(ZeroFlag, false);
            return;
        }

        var system = (descriptor.AccessRights & 0x10) == 0;
        var validType = opcode == 0x0F02 ? IsLarValidDescriptor(type, system) : IsLslValidDescriptor(type, system);
        var visible = DescriptorVisible(selector, descriptor, type);
        if (!validType || !visible)
        {
            SetFlag(ZeroFlag, false);
            return;
        }

        var value = opcode == 0x0F02
            ? (uint)(ReadDescriptorHighWord(selector) & 0x00F0FF00u)
            : descriptor.Limit;
        WriteRegister(operand.Reg, width, value);
        SetFlag(ZeroFlag, true);
    }

    private uint ReadDescriptorHighWord(ushort selector)
    {
        TryReadDescriptor(selector, out _, out _, out var address);
        return LinearBus.ReadDword(address + 4);
    }

    private bool VerifyDescriptorAccess(ushort selector, bool read)
    {
        if (!TryReadDescriptor(selector, out var descriptor, out var type, out _)) return false;
        var access = descriptor.AccessRights;
        if ((access & 0x80) == 0 || (access & 0x10) == 0) return false;
        var code = (type & 8) != 0;
        if (read ? code && (type & 2) == 0 : code || (type & 2) == 0) return false;
        return DescriptorVisible(selector, descriptor, type);
    }

    private void LoadLocalDescriptorTable(ushort selector)
    {
        if ((selector & 0xFFF8) == 0)
        {
            State.LdtrSelector = 0; State.LdtrCache = default; return;
        }
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var descriptor, out var type, out _)
            || (descriptor.AccessRights & 0x10) != 0 || type != 2)
            throw new Cpu80386FaultException(13, "LLDT wskazuje nieprawidłowy deskryptor LDT.", SelectorErrorCode(selector));
        if ((descriptor.AccessRights & 0x80) == 0)
            throw new Cpu80386FaultException(11, "Deskryptor LDT nie jest obecny.", SelectorErrorCode(selector));
        State.LdtrSelector = selector; State.LdtrCache = descriptor;
    }

    private void LoadTaskRegister(ushort selector)
    {
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var descriptor, out var type, out var address)
            || (descriptor.AccessRights & 0x10) != 0 || type is not (1 or 9))
            throw new Cpu80386FaultException(13, "LTR wymaga dostępnego deskryptora TSS (286: typ 1, 386: typ 9).", SelectorErrorCode(selector));
        if ((descriptor.AccessRights & 0x80) == 0)
            throw new Cpu80386FaultException(11, "Deskryptor TSS nie jest obecny.", SelectorErrorCode(selector));
        var access = (byte)(descriptor.AccessRights | 2);
        LinearBus.Write(address + 5, access);
        State.TrSelector = selector; State.TrCache = descriptor with { AccessRights = access };
        // Mapa I/O istnieje tylko w TSS 386; TSS 286 (DOSX, Windows w trybie standard) jej nie ma.
        State.IoMapBase = type == 9 && descriptor.Limit >= 0x67
            ? LinearBus.ReadWord(descriptor.Base + 102)
            : ushort.MaxValue;
    }

    /// <summary>
    /// Stos docelowy zmiany poziomu uprawnień z TR. TSS 386 (typ 9/B): ESP0/SS0 od +4, co 8 bajtów. TSS 286 (typ 1/3): SP0/SS0 (słowa) od +2, co 4 bajty
    /// (DOSX i Windows w trybie standard ładują TSS 286).
    /// </summary>
    private bool TryReadTssStack(int newCpl, bool system, out uint stackPointer, out ushort stackSelector)
    {
        stackPointer = 0; stackSelector = 0;
        var tr = State.TrCache;
        if (!tr.Valid) return false;
        var is286 = (tr.AccessRights & 0x0D) == 0x01;
        var offset = is286 ? (uint)(newCpl * 4 + 2) : (uint)(newCpl * 8 + 4);
        var last = offset + (is286 ? 3u : 5u);
        if (last > tr.Limit) return false;
        if (system)
        {
            if (is286)
            {
                stackPointer = ReadSystemWord(tr.Base + offset);
                stackSelector = ReadSystemWord(tr.Base + offset + 2);
            }
            else
            {
                stackPointer = ReadSystemDword(tr.Base + offset);
                stackSelector = ReadSystemWord(tr.Base + offset + 4);
            }
        }
        else
        {
            var bus = LinearBus;
            if (is286)
            {
                stackPointer = bus.ReadWord(tr.Base + offset);
                stackSelector = bus.ReadWord(tr.Base + offset + 2);
            }
            else
            {
                stackPointer = bus.ReadDword(tr.Base + offset);
                stackSelector = bus.ReadWord(tr.Base + offset + 4);
            }
        }
        return true;
    }

    private void RequireRingZero()
    {
        if (CurrentPrivilegeLevel != 0) throw new Cpu80386FaultException(13, "Instrukcja wymaga CPL 0.");
    }

    /// <summary>Tryb chroniony właściwy: PE=1 i bez V86. SLDT/STR/LLDT/LTR/VERR/VERW/LAR/LSL/ARPL w trybie rzeczywistym i V86 zgłaszają #UD.</summary>
    private bool InProtectedModeProper => (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0;

    private void ExecuteAdjustRpl(ref Cpu80386Decoder decoder)
    {
        if (!InProtectedModeProper) throw new Cpu80386FaultException(6, "ARPL wymaga trybu chronionego; w trybie rzeczywistym i V86 daje #UD (Windows 386 używa tego jako punktu przerwania V86).");
        var operand = decoder.DecodeModRm();
        var destination = (ushort)ReadOperand(operand, 16);
        var source = (ushort)ReadRegister(operand.Reg, 16);
        var modified = (destination & 3) < (source & 3);
        if (modified) WriteOperand(operand, 16, (uint)((destination & 0xFFFC) | (source & 3)));
        SetFlag(ZeroFlag, modified);
    }
}
