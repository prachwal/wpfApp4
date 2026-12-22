namespace WpfApp4.Emu.Cpu.I80286;

public sealed partial class Cpu80286
{
    private void RegisterAdvancedInstructions()
    {
        Opcodes.Register(0xFF, (byte)0x60, opcode => PushAll());
        Opcodes.Register(0xFF, (byte)0x61, opcode => PopAll());
        Opcodes.Register(0xFF, (byte)0x62, opcode => Bound());
        Opcodes.Register(0xFF, (byte)0x68, opcode => Push16(ReadImm16()));
        Opcodes.Register(0xFF, (byte)0x6A, opcode => Push16(unchecked((ushort)(sbyte)ReadImm8())));
        Opcodes.Register(0xFF, (byte)0x69, opcode => ImulImmediate(wordImmediate: true));
        Opcodes.Register(0xFF, (byte)0x6B, opcode => ImulImmediate(wordImmediate: false));
        Opcodes.Register(0xFF, (byte)0xC0, opcode => ExecuteGrp2(word: false, useCl: false, immediateCount: true));
        Opcodes.Register(0xFF, (byte)0xC1, opcode => ExecuteGrp2(word: true, useCl: false, immediateCount: true));
        Opcodes.Register(0xFF, (byte)0xC8, opcode => Enter());
        Opcodes.Register(0xFF, (byte)0xC9, opcode => Leave());
        Opcodes.Register(0xFF, (byte)0x0F, opcode => Execute0F());
        Opcodes.Register(0xFF, (byte)0x63, opcode => Arpl());
        Opcodes.Register(0xFE, (byte)0x6C, opcode => ExecuteStringIo(input: true, word: (opcode & 1) != 0));
        Opcodes.Register(0xFE, (byte)0x6E, opcode => ExecuteStringIo(input: false, word: (opcode & 1) != 0));

        BaseCycles.Register(0xFF, (byte)0x60, 17);
        BaseCycles.Register(0xFF, (byte)0x61, 19);
        BaseCycles.Register(0xFF, (byte)0x62, 13);
        BaseCycles.Register(0xFF, (byte)0x68, 3);
        BaseCycles.Register(0xFF, (byte)0x6A, 3);
        BaseCycles.Register(0xFF, (byte)0x69, 21);
        BaseCycles.Register(0xFF, (byte)0x6B, 21);
        BaseCycles.Register(0xFF, (byte)0xC0, 8);
        BaseCycles.Register(0xFF, (byte)0xC1, 8);
        BaseCycles.Register(0xFF, (byte)0xC8, 11);
        BaseCycles.Register(0xFF, (byte)0xC9, 5);
        BaseCycles.Register(0xFE, (byte)0x6C, 5);
        BaseCycles.Register(0xFE, (byte)0x6E, 5);
        BaseCycles.Register(0xFF, (byte)0x0F, 2);
    }

    private void PushAll()
    {
        ushort originalSp = _state.SP;
        Push16(_state.AX);
        Push16(_state.CX);
        Push16(_state.DX);
        Push16(_state.BX);
        Push16(originalSp);
        Push16(_state.BP);
        Push16(_state.SI);
        Push16(_state.DI);
    }

    private void PopAll()
    {
        _state.DI = Pop16();
        _state.SI = Pop16();
        _state.BP = Pop16();
        _ = Pop16();
        _state.BX = Pop16();
        _state.DX = Pop16();
        _state.CX = Pop16();
        _state.AX = Pop16();
    }

    private void Bound()
    {
        byte modrm = ReadModRm8();
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        if (!rm.IsMemory) { RaiseUndefinedOpcode(); return; }
        int value = (short)GetReg16((modrm >> 3) & 7);
        short lower = (short)ReadMem16(rm.Segment, rm.Offset, rm.SegmentRegister);
        short upper = (short)ReadMem16(rm.Segment, unchecked((ushort)(rm.Offset + 2)), rm.SegmentRegister);
        if (value < lower || value > upper) ServiceFault(5);
        _extraCyclesThisStep -= addressCycles;
    }

    private void ImulImmediate(bool wordImmediate)
    {
        byte modrm = ReadModRm8();
        int extraCyclesBeforeAddress = _extraCyclesThisStep;
        var rm = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - extraCyclesBeforeAddress;
        short source = (short)ReadRm16(rm);
        short immediate = wordImmediate ? (short)ReadImm16() : (sbyte)ReadImm8();
        int product = source * immediate;
        SetReg16((modrm >> 3) & 7, (ushort)product);
        _state.CF = _state.OF = product != (short)product;
        if (rm.IsMemory) _extraCyclesThisStep += _exactTimingEnabled ? 5 : 24 - 21 - addressCycles;
    }

    private void Enter()
    {
        // A fault anywhere inside ENTER is restartable with the original SS:SP, so the exception
        // frame is pushed on the pre-instruction stack (hardware-captured ENTER vectors).
        _restoreStackOnFault = true;
        ushort allocation = ReadImm16();
        int nesting = ReadImm8() & 0x1F;
        Push16(_state.BP);
        ushort frame = _state.SP;
        for (int level = 1; level < nesting; level++)
        {
            _state.BP = (ushort)(_state.BP - 2);
            Push16(ReadMem16(_state.SS, _state.BP, Cpu80286SegmentRegister.SS));
        }
        if (nesting != 0) Push16(frame);
        _state.BP = frame;
        _state.SP = (ushort)(_state.SP - allocation);
        _extraCyclesThisStep += nesting switch
        {
            0 => 0,
            1 => 4,
            _ => 1 + 4 * nesting,
        };
    }

    private void Leave()
    {
        _state.SP = _state.BP;
        _state.BP = Pop16();
    }

    private void Execute0F()
    {
        byte second = ReadImm8();
        switch (second)
        {
            case 0x00: Execute0F00(); return;
            case 0x01: Execute0F01(); return;
            case 0x02:
            case 0x03: Execute0F02(second == 0x02); return;
            case 0x05:
                if (_state.ProtectedModeEnabled && CurrentPrivilegeLevel != 0) ServiceProtectedFault(13, 0);
                LoadAll();
                return;
            case 0x06:
                if (_state.ProtectedModeEnabled && CurrentPrivilegeLevel != 0)
                    ServiceProtectedFault(13, 0);
                _state.MachineStatusWord &= 0xFFF7;
                return;
            default: RaiseUndefinedOpcode(); return;
        }
    }

    /// <summary>
    /// Po LOADALL bazy ukrytych rejestrów segmentów mogą wychodzić poza <c>selektor &lt;&lt; 4</c> (HIMEM.SYS kopiuje tak do pamięci rozszerzonej
    /// bez wchodzenia w tryb chroniony); wtedy adresy w trybie rzeczywistym liczone są z baz, a nie z selektorów.
    /// </summary>
    private bool _realModeCachesCustom;

    /// <summary>
    /// LOADALL (0F 05, nieudokumentowany rozkaz 80286): ładuje cały stan procesora z 102-bajtowej tabeli pod 000800h
    /// (MSW 806h, TR 816h, FLAGS 818h, IP 81Ah, LDT, DS, SS, CS, ES, DI, SI, BP, SP, BX, DX, CX, AX od 81Ch, potem bufory ES 836h, CS 83Ch, SS 842h, DS 848h, GDTR 84Eh, LDT 854h, IDTR 85Ah, TSS 860h;
    /// wpis bufora: 3 bajty bazy, bajt praw dostępu, 2 bajty limitu). Układ zweryfikowany na tabeli budowanej przez HIMEM.SYS 2.77.
    /// </summary>
    private void LoadAll()
    {
        const uint table = 0x800;
        ushort Word(int offset) => (ushort)(_bus.Read(table + (uint)offset) | _bus.Read(table + (uint)offset + 1) << 8);
        uint Base24(int offset) => (uint)(_bus.Read(table + (uint)offset) | _bus.Read(table + (uint)offset + 1) << 8 | _bus.Read(table + (uint)offset + 2) << 16);
        Cpu80286SegmentCache Descriptor(int offset, ushort selector) => new(selector, Base24(offset), Word(offset + 4), _bus.Read(table + (uint)offset + 3), true);

        _state.MachineStatusWord = (ushort)(Word(0x06) | (_state.MachineStatusWord & 1)); // LOADALL cannot clear PE
        _state.TrSelector = Word(0x16);
        _state.Flags = Word(0x18);
        _state.IP = Word(0x1A);
        _state.LdtrSelector = Word(0x1C);
        _state.DS = Word(0x1E);
        _state.SS = Word(0x20);
        _state.CS = Word(0x22);
        _state.ProtectedModeEntryPending = false;
        _state.ES = Word(0x24);
        _state.DI = Word(0x26);
        _state.SI = Word(0x28);
        _state.BP = Word(0x2A);
        _state.SP = Word(0x2C);
        _state.BX = Word(0x2E);
        _state.DX = Word(0x30);
        _state.CX = Word(0x32);
        _state.AX = Word(0x34);
        _state.EsCache = Descriptor(0x36, _state.ES);
        _state.CsCache = Descriptor(0x3C, _state.CS);
        _state.SsCache = Descriptor(0x42, _state.SS);
        _state.DsCache = Descriptor(0x48, _state.DS);
        _state.GdtrBase = Base24(0x4E);
        _state.GdtrLimit = Word(0x52);
        _state.LdtrCache = Descriptor(0x54, _state.LdtrSelector);
        _state.IdtrBase = Base24(0x5A);
        _state.IdtrLimit = Word(0x5E);
        _state.TrCache = Descriptor(0x60, _state.TrSelector);
        _realModeCachesCustom = _state.EsCache.Base != (uint)_state.ES << 4 || _state.CsCache.Base != (uint)_state.CS << 4
            || _state.SsCache.Base != (uint)_state.SS << 4 || _state.DsCache.Base != (uint)_state.DS << 4;
        FlushPrefetchQueue();
        _extraCyclesThisStep += 190; // Intel: LOADALL = 195 taktów
    }

    private void Execute0F00()
    {
        if (!_state.ProtectedModeEnabled) { RaiseUndefinedOpcode(); return; }
        byte modrm = ReadModRm8();
        int operation = (modrm >> 3) & 7;
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var operand = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        int targetCycles;
        switch (operation)
        {
            case 0: WriteRm16(operand, _state.LdtrSelector); targetCycles = operand.IsMemory ? 3 : 2; break;
            case 1: WriteRm16(operand, _state.TrSelector); targetCycles = operand.IsMemory ? 3 : 2; break;
            case 2:
            case 3:
                if (CurrentPrivilegeLevel != 0) { ServiceProtectedFault(13, 0); return; }
                if (operation == 2) LoadLocalDescriptorTable(ReadRm16(operand));
                else LoadTaskRegister(ReadRm16(operand));
                targetCycles = operand.IsMemory ? 19 : 17;
                break;
            case 4:
            case 5:
                _state.ZF = VerifySelector(ReadRm16(operand), operation == 5);
                targetCycles = operand.IsMemory ? 16 : 14;
                break;
            default: RaiseUndefinedOpcode(); return;
        }
        _extraCyclesThisStep += targetCycles - 2 - addressCycles;
    }

    private void Execute0F01()
    {

        byte modrm = ReadModRm8();
        int operation = (modrm >> 3) & 7;
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var operand = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        int targetCycles;
        switch (operation)
        {
            case 0:
            case 1:
                if (!operand.IsMemory) { RaiseUndefinedOpcode(); return; }
                StoreDescriptorTable(operand, operation == 0 ? _state.GdtrLimit : _state.IdtrLimit,
                    operation == 0 ? _state.GdtrBase : _state.IdtrBase);
                targetCycles = operation == 0 ? 11 : 12;
                break;
            case 2:
            case 3:
                if (_state.ProtectedModeEnabled && CurrentPrivilegeLevel != 0)
                {
                    ServiceProtectedFault(13, 0);
                    return;
                }
                if (!operand.IsMemory) { RaiseUndefinedOpcode(); return; }
                LoadDescriptorTable(operand, idt: operation == 3);
                targetCycles = operation == 2 ? 11 : 12;
                break;
            case 4:
                WriteRm16(operand, _state.MachineStatusWord);
                targetCycles = operand.IsMemory ? 3 : 2;
                break;
            case 6:
                if (_state.ProtectedModeEnabled && CurrentPrivilegeLevel != 0)
                {
                    ServiceProtectedFault(13, 0);
                    return;
                }
                ushort msw = (ushort)((_state.MachineStatusWord & 1) | (ReadRm16(operand) & 0x000F));
                if (!_state.ProtectedModeEnabled && (msw & 1) != 0) _state.ProtectedModeEntryPending = true;
                _state.MachineStatusWord = msw;
                targetCycles = operand.IsMemory ? 6 : 3;
                break;
            default: RaiseUndefinedOpcode(); return;
        }
        _extraCyclesThisStep += targetCycles - 2 - addressCycles;
    }

    private void StoreDescriptorTable(RmOperand operand, ushort limit, uint baseAddress)
    {
        if (!operand.IsMemory) { RaiseUndefinedOpcode(); return; }
        if (operand.Offset > 0xFFFA) { ServiceFault(13); return; }
        WriteMem16(operand.Segment, operand.Offset, limit, segmentRegister: operand.SegmentRegister);
        WriteMem16(operand.Segment, unchecked((ushort)(operand.Offset + 2)), (ushort)baseAddress, segmentRegister: operand.SegmentRegister);
        WriteMem16(operand.Segment, unchecked((ushort)(operand.Offset + 4)), (ushort)(baseAddress >> 16), segmentRegister: operand.SegmentRegister);
    }

    private void LoadDescriptorTable(RmOperand operand, bool idt)
    {
        if (!operand.IsMemory) { RaiseUndefinedOpcode(); return; }
        if (operand.Offset > 0xFFFA) { ServiceFault(13); return; }
        ushort limit = ReadMem16(operand.Segment, operand.Offset, operand.SegmentRegister);
        uint baseAddress = ReadMem16(operand.Segment, unchecked((ushort)(operand.Offset + 2)), operand.SegmentRegister);
        baseAddress |= (uint)(ReadMem16(operand.Segment, unchecked((ushort)(operand.Offset + 4)), operand.SegmentRegister) & 0xFF) << 16;
        if (idt) { _state.IdtrLimit = limit; _state.IdtrBase = baseAddress; }
        else { _state.GdtrLimit = limit; _state.GdtrBase = baseAddress; }
    }

    private void ExecuteStringIo(bool input, bool word)
    {
        if (!CheckIoPrivilege()) return;
        if (_repPrefix == RepPrefix.None)
        {
            ExecuteStringIoElement(input, word);
            return;
        }

        int iterations = 0;
        while (_state.CX != 0)
        {
            _state.CX--;
            _stringDestinationFault = false;
            try
            {
                ExecuteStringIoElement(input, word);
            }
            catch (FaultAbortException)
            {
                if (_stringDestinationFault) _state.CX--;
                throw;
            }
            iterations++;
            if (_state.PendingNmi || (_state.PendingMaskableInterrupt && _state.IF))
            {
                _state.IP = _lastPrefixIp;
                break;
            }
        }
        _extraCyclesThisStep += iterations * 4;
    }

    private void ExecuteStringIoElement(bool input, bool word)
    {
        int delta = word ? 2 : 1;
        if (_state.DF) delta = -delta;
        if (input)
        {
            // INSB/INSW write to ES:DI; the 80286 advances DI before the write.
            ushort destinationIndex = _state.DI;
            _state.DI = (ushort)(_state.DI + delta);
            _stringDestinationFault = true;
            if (word) WriteMem16(_state.ES, destinationIndex, _ports.ReadWord(_state.DX), segmentRegister: Cpu80286SegmentRegister.ES);
            else WriteMem8(_state.ES, destinationIndex, _ports.ReadByte(_state.DX), segmentRegister: Cpu80286SegmentRegister.ES);
        }
        else
        {
            ushort sourceSegment = _segmentOverride ?? _state.DS;
            var sourceRole = _segmentOverride is null ? Cpu80286SegmentRegister.DS : _segmentOverrideRegister;
            ushort sourceIndex = _state.SI;
            _state.SI = (ushort)(_state.SI + delta);
            if (word) _ports.WriteWord(_state.DX, ReadMem16(sourceSegment, sourceIndex, sourceRole));
            else _ports.WriteByte(_state.DX, ReadMem8(sourceSegment, sourceIndex, segmentRegister: sourceRole));
        }
    }

    private void RaiseUndefinedOpcode()
    {
        ServiceFault(6);
    }

    private void Execute0F02(bool loadAccessRights)
    {
        if (!_state.ProtectedModeEnabled) { RaiseUndefinedOpcode(); return; }
        byte modrm = ReadModRm8();
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var operand = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        ushort selector = ReadRm16(operand);
        int target = (modrm >> 3) & 7;
        if (TryReadDescriptor(selector, out var descriptor, out _) && DescriptorVisible(descriptor, selector))
        {
            SetReg16(target, loadAccessRights ? (ushort)(descriptor.AccessRights << 8) : descriptor.Limit);
            _state.ZF = true;
        }
        else
        {
            _state.ZF = false;
        }
        _extraCyclesThisStep += (operand.IsMemory ? 16 : 14) - 2 - addressCycles;
    }

    private void Arpl()
    {
        if (!_state.ProtectedModeEnabled) { RaiseUndefinedOpcode(); return; }
        byte modrm = ReadModRm8();
        int cyclesBeforeAddress = _extraCyclesThisStep;
        var operand = DecodeRm(modrm);
        int addressCycles = _extraCyclesThisStep - cyclesBeforeAddress;
        ushort destination = ReadRm16(operand);
        ushort source = GetReg16((modrm >> 3) & 7);
        byte destinationRpl = (byte)(destination & 3);
        byte sourceRpl = (byte)(source & 3);
        _state.ZF = destinationRpl < sourceRpl;
        if (_state.ZF)
            WriteRm16(operand, (ushort)((destination & 0xFFFC) | sourceRpl));
        _extraCyclesThisStep += (operand.IsMemory ? 11 : 10) - addressCycles;
    }
}
