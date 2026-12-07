using System.Buffers.Binary;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 protected-mode interrupt/trap gates and same-level IRET.</summary>
public sealed partial class Cpu80386
{
    private void DeliverInterrupt(byte vector, uint returnEip, bool software)
    {
        if ((State.CR0 & 1) != 0) DeliverProtectedInterrupt(vector, returnEip, software);
        else DeliverRealModeInterrupt(vector, (ushort)returnEip);
    }

    private bool TryDeliverInterrupt(byte vector, uint returnEip, bool software)
    {
        if ((State.CR0 & 1) != 0) return DeliverProtectedInterruptCore(vector, returnEip, software, hasErrorCode: false, errorCode: 0, throwOnFault: false);
        DeliverRealModeInterrupt(vector, (ushort)returnEip);
        return true;
    }

    private void CallProtectedFar(ushort selector, uint returnEip, int operandWidth, uint directTarget)
    {
        if (!TryReadDescriptor(selector, out var descriptor, out var type, out var descriptorAddress))
            throw new Cpu80386FaultException(13, "CALL wskazuje nieprawidłowy selektor.", SelectorErrorCode(selector));
        if ((descriptor.AccessRights & 0x10) != 0)
        {
            var oldCs = State.CS;
            LoadProtectedCodeSegment(selector, directTarget);
            Push(oldCs, operandWidth); Push(returnEip, operandWidth);
            State.EIP = directTarget;
            return;
        }
        if (type == 9)
        {
            var taskDpl = (descriptor.AccessRights >> 5) & 3;
            if (CurrentPrivilegeLevel > taskDpl || (selector & 3) > taskDpl)
                throw new Cpu80386FaultException(13, "TSS blokuje bezpośredni CALL.", SelectorErrorCode(selector));
            SwitchTask(selector, nested: true, returning: false, savedEip: returnEip);
            return;
        }
        if (type is not (4 or 12))
            throw new Cpu80386FaultException(13, "CALL wskazuje niedozwolony deskryptor systemowy.", SelectorErrorCode(selector));
        if ((type == 4 && LinearBus.ReadWord(descriptorAddress + 6) != 0)
            || (type == 12 && (LinearBus.Read(descriptorAddress + 4) & 0xE0) != 0))
            throw new Cpu80386FaultException(13, "CALL zawiera niezerowe pola zastrzeżone w bramie.", SelectorErrorCode(selector));
        var gateDpl = (byte)((descriptor.AccessRights >> 5) & 3);
        if (CurrentPrivilegeLevel > gateDpl || (selector & 3) > gateDpl)
            throw new Cpu80386FaultException(13, "Brama CALL blokuje dostęp.", SelectorErrorCode(selector));
        if ((descriptor.AccessRights & 0x80) == 0)
            throw new Cpu80386FaultException(11, "Brama CALL nie jest obecna.", SelectorErrorCode(selector));
        var gateAddress = descriptorAddress;
        var targetOffset = (uint)LinearBus.ReadWord(gateAddress);
        var targetSelector = LinearBus.ReadWord(gateAddress + 2);
        var parameterCount = LinearBus.Read(gateAddress + 4) & 0x1F;
        if (type == 12) targetOffset |= (uint)LinearBus.ReadWord(gateAddress + 6) << 16;
        if (!TryReadDescriptor(targetSelector, out var code, out var codeType, out var codeAddress)
            || (code.AccessRights & 0x18) != 0x18 || (codeType & 8) == 0)
            throw new Cpu80386FaultException(13, "Brama CALL wskazuje nieprawidłowy CS.", SelectorErrorCode(targetSelector));
        var oldCpl = CurrentPrivilegeLevel;
        var dpl = (byte)((code.AccessRights >> 5) & 3);
        var conforming = (codeType & 4) != 0;
        if (dpl > oldCpl) throw new Cpu80386FaultException(13, "Brama CALL narusza DPL kodu.", SelectorErrorCode(targetSelector));
        if ((code.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(11, "Segment kodu bramy CALL nie jest obecny.", SelectorErrorCode(targetSelector));
        if (targetOffset > code.Limit) throw new Cpu80386FaultException(13, "Cel bramy CALL przekracza limit CS.");

        var newCpl = conforming ? oldCpl : dpl;
        var privilegeChange = newCpl < oldCpl;
        var oldSs = State.SS;
        var oldSp = StackPointer;
        var stackSelector = oldSs;
        var stack = State.SsCache;
        var stackPointer = oldSp;
        var stackAddress = 0u;
        var gateWidth = type == 12 ? 32 : 16;
        if (privilegeChange)
        {
            if (!TryReadTssStack(newCpl, system: false, out stackPointer, out stackSelector))
                throw new Cpu80386FaultException(10, "Brak stosu docelowego CALL w TSS.", SelectorErrorCode(State.TrSelector));
            if ((stackSelector & 0xFFF8) == 0 || (stackSelector & 4) != 0
                || !TryReadDescriptor(stackSelector, out stack, out var stackType, out stackAddress)
                || (stack.AccessRights & 0x1A) != 0x12 || ((stack.AccessRights >> 5) & 3) != newCpl
                || (stackSelector & 3) != newCpl)
                throw new Cpu80386FaultException(10, "Nieprawidłowy stos docelowy CALL.", SelectorErrorCode(stackSelector));
            if ((stack.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(12, "Stos docelowy CALL nie jest obecny.", SelectorErrorCode(stackSelector));
            if ((stackType & 8) != 0) throw new Cpu80386FaultException(10, "TSS wskazuje kod zamiast SS.", SelectorErrorCode(stackSelector));
        }

        Span<(uint Address, uint Value)> frame = stackalloc (uint, uint)[36];
        var frameCount = 0;
        static void QueuePush(Span<(uint Address, uint Value)> frame, ref int frameCount, Cpu80386SegmentCache stack, ref uint stackPointer, int gateWidth, uint value)
        {
            var mask = stack.Default32Bit ? uint.MaxValue : 0xFFFFu;
            stackPointer = unchecked((stackPointer - (uint)(gateWidth >> 3)) & mask);
            ValidateSegmentAddress(stack, Cpu80386SegmentRegister.SS, stackPointer, gateWidth, write: true, protectedMode: true);
            frame[frameCount++] = (unchecked(stack.Base + stackPointer), value);
        }
        if (privilegeChange)
        {
            QueuePush(frame, ref frameCount, stack, ref stackPointer, gateWidth, oldSs);
            QueuePush(frame, ref frameCount, stack, ref stackPointer, gateWidth, oldSp);
            for (var i = parameterCount - 1; i >= 0; i--)
                QueuePush(frame, ref frameCount, stack, ref stackPointer, gateWidth, ReadStack(unchecked(oldSp + (uint)(i * gateWidth / 8)), gateWidth));
        }
        QueuePush(frame, ref frameCount, stack, ref stackPointer, gateWidth, State.CS);
        QueuePush(frame, ref frameCount, stack, ref stackPointer, gateWidth, returnEip);
        if (privilegeChange && (stack.AccessRights & 1) == 0)
        {
            var stackAccess = (byte)(stack.AccessRights | 1);
            LinearBus.Write(stackAddress + 5, stackAccess); stack = stack with { AccessRights = stackAccess };
        }
        var codeAccess = (byte)(code.AccessRights | 1);
        if (codeAccess != code.AccessRights) LinearBus.Write(codeAddress + 5, codeAccess);
        for (var i = 0; i < frameCount; i++)
        {
            var slot = frame[i];
            if (gateWidth == 32) LinearBus.WriteDword(slot.Address, slot.Value);
            else LinearBus.WriteWord(slot.Address, (ushort)slot.Value);
        }
        if (privilegeChange) { State.SS = stackSelector; State.SsCache = stack with { Selector = stackSelector }; }
        SetStackPointer(stackPointer);
        State.CS = (ushort)((targetSelector & 0xFFFC) | newCpl);
        State.CsCache = code with { Selector = State.CS, AccessRights = codeAccess };
        State.ProtectedModeEntryCplZero = false;
        State.EIP = targetOffset;
    }

    private void DeliverProtectedInterrupt(byte vector, uint returnEip, bool software, bool hasErrorCode = false, uint errorCode = 0)
        => DeliverProtectedInterruptCore(vector, returnEip, software, hasErrorCode, errorCode, throwOnFault: true);

    private bool FaultOrSetPending(bool throwOnFault, byte vector, string message, ushort errorCode)
    {
        if (throwOnFault) throw new Cpu80386FaultException(vector, message, errorCode);
        return SetPendingFault(vector, message, errorCode);
    }

    // perf-reviewed 2026-12-07: ReadSystemQword IDT/GDT + bulk dense-RAM interrupt/V86 stack push & IRETD pop + Intel 386/486 cycle timings;
    // measured live pc486dx2-vga (66 MHz, FreeDOS + Jemm386 V86) via MCP: 19.8-20.3 FPS (33-34%) -> 27.3-28.1 FPS (46-47%); V86 paged benchmark 665.4 ms (40 B).
    private bool DeliverProtectedInterruptCore(byte vector, uint returnEip, bool software, bool hasErrorCode, uint errorCode, bool throwOnFault)
    {
        var gateError = (ushort)(0x2 | (vector << 3));
        var gateAddress = unchecked(State.IdtrBase + (uint)vector * 8);
        if ((uint)vector * 8 + 7 > State.IdtrLimit)
            return FaultOrSetPending(throwOnFault, 13, "Wektor poza IDTR.", gateError);

        var gate = ReadSystemQword(gateAddress);
        var gateLow = (uint)gate;
        var gateHigh = (uint)(gate >> 32);
        var offset = gateLow & 0xFFFFu;
        var selector = (ushort)(gateLow >> 16);
        var reserved = (byte)gateHigh;
        var access = (byte)(gateHigh >> 8);
        var type = (byte)(access & 0x1F);
        var highOffset = (ushort)(gateHigh >> 16);
        if (type == 0x05)
        {
            if ((access & 0x10) != 0 || reserved != 0 || highOffset != 0)
                return FaultOrSetPending(throwOnFault, 13, "Nieprawidłowa brama zadania IDT.", gateError);
            if (software && CurrentPrivilegeLevel > ((access >> 5) & 3))
                return FaultOrSetPending(throwOnFault, 13, "Poziom uprzywilejowania bramy blokuje INT.", gateError);
            if ((access & 0x80) == 0) return FaultOrSetPending(throwOnFault, 11, "Brama zadania nie jest obecna.", gateError);
            SwitchTask(selector, nested: true, returning: false, savedEip: returnEip);
            if (hasErrorCode) Push(errorCode, State.CsCache.Default32Bit ? 32 : 16);
            return true;
        }
        if (type is 0x0E or 0x0F) offset |= (uint)highOffset << 16;
        if ((access & 0x10) != 0 || type is not (0x06 or 0x07 or 0x0E or 0x0F) || reserved != 0
            || (type is (0x06 or 0x07) && highOffset != 0))
            return FaultOrSetPending(throwOnFault, 13, "Nieprawidłowa brama IDT.", gateError);
        if (software && CurrentPrivilegeLevel > ((access >> 5) & 3))
            return FaultOrSetPending(throwOnFault, 13, "Poziom uprzywilejowania bramy blokuje INT.", gateError);
        if ((access & 0x80) == 0) return FaultOrSetPending(throwOnFault, 11, "Brama IDT nie jest obecna.", gateError);
        if (!TryReadDescriptor(selector, out var code, out var codeType, out var codeAddress)
            || (code.AccessRights & 0x18) != 0x18)
            return FaultOrSetPending(throwOnFault, 13, "Brama wskazuje nieprawidłowy segment kodu.", SelectorErrorCode(selector));

        var oldCpl = CurrentPrivilegeLevel;
        var dpl = (byte)((code.AccessRights >> 5) & 3);
        var conforming = (codeType & 4) != 0;
        var newCpl = conforming ? oldCpl : dpl;
        if (dpl > oldCpl || (conforming && dpl > oldCpl))
            return FaultOrSetPending(throwOnFault, 13, "Niedozwolony poziom docelowego segmentu kodu.", SelectorErrorCode(selector));
        if ((code.AccessRights & 0x80) == 0) return FaultOrSetPending(throwOnFault, 11, "Segment kodu bramy nie jest obecny.", SelectorErrorCode(selector));
        if (offset > code.Limit) return FaultOrSetPending(throwOnFault, 13, "Cel bramy przekracza limit CS.", 0);

        var width = type is 0x0E or 0x0F ? 32 : 16;
        var privilegeChange = newCpl < oldCpl;
        var oldSs = State.SS;
        var oldSp = StackPointer;
        var oldCs = State.CS;
        var oldFlags = State.RawEflags;
        var fromV86 = (oldFlags & 0x20000) != 0;
        var stack = State.SsCache;
        var stackSelector = oldSs;
        var stackPointer = oldSp;
        var stackAddress = 0u;
        if (privilegeChange)
        {
            if (!TryReadTssStack(newCpl, system: true, out stackPointer, out stackSelector))
                return FaultOrSetPending(throwOnFault, 10, "Brak stosu ring docelowego w TSS.", SelectorErrorCode(State.TrSelector));
            if ((stackSelector & 0xFFF8) == 0 || (stackSelector & 4) != 0
                || !TryReadDescriptor(stackSelector, out stack, out var stackType, out stackAddress)
                || (stack.AccessRights & 0x1A) != 0x12 || ((stack.AccessRights >> 5) & 3) != newCpl
                || (stackSelector & 3) != newCpl)
                return FaultOrSetPending(throwOnFault, 10, "Nieprawidłowy selektor stosu z TSS.", SelectorErrorCode(stackSelector));
            if ((stack.AccessRights & 0x80) == 0)
                return FaultOrSetPending(throwOnFault, 12, "Stos ring docelowego nie jest obecny.", SelectorErrorCode(stackSelector));
            if ((stackType & 8) != 0) return FaultOrSetPending(throwOnFault, 10, "TSS wskazuje kod zamiast danych dla SS.", SelectorErrorCode(stackSelector));
        }

        Span<(uint Address, uint Value)> frame = stackalloc (uint, uint)[16];
        var frameCount = 0;
        bool TryQueuePush(Span<(uint Address, uint Value)> frameSpan, ref int count, Cpu80386SegmentCache st, ref uint sp, int w, uint value)
        {
            var mask = st.Default32Bit ? uint.MaxValue : 0xFFFFu;
            sp = unchecked((sp - (uint)(w >> 3)) & mask);
            if (throwOnFault)
            {
                ValidateSegmentAddress(st, Cpu80386SegmentRegister.SS, sp, w, write: true, protectedMode: true);
            }
            else
            {
                if (!st.Valid) return SetPendingFault(12, "Użyto nieważnego selektora segmentu.");
                var rights = st.AccessRights;
                var isCode = (rights & 0x18) == 0x18;
                if (isCode || (rights & 2) == 0) return SetPendingFault(12, "Niedozwolony dostęp do segmentu.");
                var last = (ulong)sp + (uint)((w >> 3) - 1);
                var expandDown = (rights & 4) != 0;
                var upperBound = st.Default32Bit ? uint.MaxValue : 0xFFFFu;
                if (expandDown ? sp <= st.Limit || last > upperBound : last > st.Limit)
                    return SetPendingFault(12, "Operand przekracza limit segmentu.");
            }
            frameSpan[count++] = (unchecked(st.Base + sp), value);
            return true;
        }
        if (fromV86)
        {
            if (!TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, State.GS)
                || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, State.FS)
                || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, State.DS)
                || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, State.ES))
                return false;
        }
        if (privilegeChange)
        {
            if (!TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, oldSs)
                || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, fromV86 ? State.ESP : oldSp))
                return false;
        }
        if (!TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, oldFlags)
            || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, oldCs)
            || !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, returnEip))
            return false;
        if (hasErrorCode && !TryQueuePush(frame, ref frameCount, stack, ref stackPointer, width, errorCode))
            return false;

        if ((stack.AccessRights & 1) == 0 && privilegeChange)
        {
            var stackAccess = (byte)(stack.AccessRights | 1);
            WriteSystemByte(stackAddress + 5, stackAccess);
            stack = stack with { AccessRights = stackAccess };
        }
        var codeAccess = (byte)(code.AccessRights | 1);
        if (codeAccess != code.AccessRights) WriteSystemByte(codeAddress + 5, codeAccess);
        if (width == 32 && frameCount > 0 && stack.Default32Bit)
        {
            var topLinear = frame[frameCount - 1].Address;
            var byteLen = (uint)(frameCount * 4);
            if ((topLinear & 0xFFFu) + byteLen <= 0x1000u)
            {
                var physTop = (int)State.CR0 >= 0 ? topLinear : TranslateLinearWritePaged(topLinear, supervisor: privilegeChange);
                if (IsDirectRam(physTop, byteLen))
                {
                    var span = _denseRam.AsSpan((int)physTop, (int)byteLen);
                    for (var k = 0; k < frameCount; k++)
                        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(k * 4, 4), frame[frameCount - 1 - k].Value);
                    goto FrameWritten;
                }
            }
        }
        var frameBus = privilegeChange ? SystemLinearBus : LinearBus;
        for (var i = 0; i < frameCount; i++)
        {
            var slot = frame[i];
            if (width == 32) frameBus.WriteDword(slot.Address, slot.Value);
            else frameBus.WriteWord(slot.Address, (ushort)slot.Value);
        }
        FrameWritten:

        if (privilegeChange) { State.SS = stackSelector; State.SsCache = stack with { Selector = stackSelector }; }
        SetStackPointer(stackPointer);
        State.CS = (ushort)((selector & 0xFFFC) | newCpl);
        State.CsCache = code with { Selector = State.CS, AccessRights = codeAccess };
        State.ProtectedModeEntryCplZero = false;
        if (fromV86)
        {
            State.ES = State.DS = State.FS = State.GS = 0;
            State.EsCache = State.DsCache = State.FsCache = State.GsCache = default;
        }
        State.EIP = offset;
        State.ClearSystemFlags(0x100u | 0x10000u | 0x4000u | 0x20000u);
        if (type is 0x06 or 0x0E) State.ClearSystemFlags(0x200u);
        State.Halted = false;
        if (software)
        {
            // Intel i486 Data Sheet Table 10.1 (PM INT same=44, inter/V86=71); Intel 80386 PRM Ch. 17 (same=59, V86=82, inter=99).
            if (_is486)
                _extraCycles += privilegeChange || fromV86 ? 41 : 14;
            else
                _extraCycles += fromV86 ? 45 : privilegeChange ? 62 : 22;
        }
        return true;
    }

    private void DeliverProtectedFault(byte vector, string message, ushort errorCode)
    {
        var faultEip = State.EIP;
        var faultCr2 = State.CR2;
        var faultCsBase = State.CsCache.Base;
        var faultSsBase = State.SsCache.Base;
        var faultEsp = State.ESP;
        var pendingVector = vector;
        var pendingMessage = message;
        var pendingErrorCode = errorCode;
        while (true)
        {
            try
            {
                DeliverProtectedInterrupt(pendingVector, State.EIP, software: false,
                    hasErrorCode: HasErrorCode(pendingVector), errorCode: pendingErrorCode);
                return;
            }
            catch (Cpu80386FaultException deliveryFault)
            {
                if (pendingVector == 8)
                {
                    var pdeAddress = (State.CR3 & 0xFFFFF000) + ((faultCr2 >> 22) * 4);
                    var pde = ReadPhysicalDword(pdeAddress);
                    var pageTableBase = pde & 0xFFFFF000;
                    var pteAddress = pageTableBase + (((faultCr2 >> 12) & 0x3FF) * 4);
                    var pte = ReadPhysicalDword(pteAddress);
                    var nearbyPtes = string.Join(",", Enumerable.Range(7, 6)
                        .Select(index => $"{index}:{ReadPhysicalDword(pageTableBase + (uint)(index * 4)):X8}"));
                    var faultStack = unchecked(faultSsBase + faultEsp);
                    LastShutdownFault = $"#{vector} ec={errorCode:X4} EIP={faultEip:X8} CR2={faultCr2:X8}; #DF delivery caused #{deliveryFault.Vector} ec={deliveryFault.ErrorCode:X4} EIP={State.EIP:X8} CR2={State.CR2:X8}; CR0={State.CR0:X8} CR3={State.CR3:X8} PDE={pde:X8}@{pdeAddress:X8} PTE={pte:X8}@{pteAddress:X8} PTE[7..12]={nearbyPtes} ESP={faultEsp:X8} CS={State.CS:X4}/{faultCsBase:X8} D={State.CsCache.Default32Bit} lim={State.CsCache.Limit:X8} SS={State.SS:X4}/{faultSsBase:X8} B={State.SsCache.Default32Bit} lim={State.SsCache.Limit:X8} SS:ESP={faultStack:X8} CPL={CurrentPrivilegeLevel}; ({message}; {deliveryFault.Message}).";
                    State.Shutdown = true;
                    State.Halted = true;
                    return;
                }
                if (IsDoubleFaultPair(pendingVector, deliveryFault.Vector))
                {
                    pendingVector = 8;
                    pendingMessage = "Błąd podczas dostarczania wyjątku.";
                    pendingErrorCode = 0;
                }
                else
                {
                    pendingVector = deliveryFault.Vector;
                    pendingMessage = deliveryFault.Message;
                    pendingErrorCode = deliveryFault.ErrorCode;
                }
            }
        }
    }

    private static bool IsDoubleFaultPair(byte first, byte second)
    {
        static bool IsContributory(byte vector) => vector is 0 or 10 or 11 or 12 or 13;
        return IsContributory(first) && IsContributory(second)
            || first == 14 && (second == 14 || IsContributory(second));
    }

    private static bool HasErrorCode(byte vector) => vector is 8 or 10 or 11 or 12 or 13 or 14 or 17;

    private bool ExecuteProtectedIret(ref Cpu80386Decoder decoder, int width)
    {
        var oldCpl = CurrentPrivilegeLevel;
        var oldIopl = (State.SystemEflags >> 12) & 3;
        var virtual8086 = (State.SystemEflags & 0x20000) != 0;
        var bytes = (uint)(width >> 3);
        var oldSp = StackPointer;
        if (virtual8086 && oldIopl < 3)
            return SetPendingFault(13, "IRET w V86 wymaga IOPL 3.");
        bool TryStackValue(uint offset, out uint val)
        {
            if (!TryCheckedAddress(Cpu80386SegmentRegister.SS, unchecked(oldSp + offset), width, write: false, out var addr))
            {
                val = 0;
                return false;
            }
            val = ReadLinear(addr, width);
            return true;
        }
        if (virtual8086)
        {
            if (!TryStackValue(0, out var vmEip)
                || !TryStackValue(bytes, out var vmCsWord)
                || !TryStackValue(bytes * 2, out var vmFlags))
                return false;
            var vmCs = (ushort)vmCsWord;
            var vmFlagMask = State.EflagsMask & ~0x00020000u;
            var vmRestoredFlags = (State.RawEflags & ~vmFlagMask) | (vmFlags & vmFlagMask);
            vmRestoredFlags = (vmRestoredFlags & ~0x3000u) | (State.RawEflags & 0x3000u);
            State.EFLAGS = vmRestoredFlags;
            LoadRealSegment(1, vmCs);
            SetStackPointer(unchecked((oldSp + bytes * 3) & StackAddressMask));
            decoder.SetNextEipExact(vmEip);
            _extraCycles += _is486 ? 5 : 6;
            return true;
        }
        // W trybie chronionym IRET nie zależy od IOPL (tylko w V86); IF/IOPL chronią maski niżej.
        uint newEip = 0, newCsWord = 0, newFlags = 0;
        var fastHeaderRead = false;
        if (width == 32 && oldCpl == 0)
        {
            ref readonly var ss = ref State.SegmentCaches[(int)Cpu80386SegmentRegister.SS];
            if (ss.Valid && ss.Default32Bit && (ss.AccessRights & 0x1E) == 0x12 && (ulong)oldSp + 11UL <= ss.Limit)
            {
                var baseLinear = unchecked(ss.Base + oldSp);
                if ((ulong)oldSp + 35UL <= ss.Limit && (baseLinear & 0xFFFu) <= 0xFDCu)
                {
                    var phys = (int)State.CR0 >= 0 ? baseLinear : TranslateLinearReadPaged(baseLinear, supervisor: false);
                    if (IsDirectRam(phys, 36))
                    {
                        var span = _denseRam.AsSpan((int)phys, 36);
                        newEip = BinaryPrimitives.ReadUInt32LittleEndian(span);
                        newCsWord = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4));
                        newFlags = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
                        if ((newFlags & 0x20000) != 0)
                        {
                            var newEsp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12, 4));
                            var newSs = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16, 4));
                            var newEs = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20, 4));
                            var newDs = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(24, 4));
                            var newFs = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(28, 4));
                            var newGs = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(32, 4));
                            State.EFLAGS = newFlags;
                            LoadRealSegment(1, (ushort)newCsWord); LoadRealSegment(2, (ushort)newSs);
                            LoadRealSegment(0, (ushort)newEs); LoadRealSegment(3, (ushort)newDs);
                            LoadRealSegment(4, (ushort)newFs); LoadRealSegment(5, (ushort)newGs);
                            State.ESP = newEsp;
                            decoder.SetNextEipExact(newEip);
                            _extraCycles += _is486 ? 45 : 28;
                            return true;
                        }
                        fastHeaderRead = true;
                    }
                }
                else if ((baseLinear & 0xFFFu) <= 0xFF4u)
                {
                    var phys = (int)State.CR0 >= 0 ? baseLinear : TranslateLinearReadPaged(baseLinear, supervisor: false);
                    if (IsDirectRam(phys, 12))
                    {
                        var span = _denseRam.AsSpan((int)phys, 12);
                        newEip = BinaryPrimitives.ReadUInt32LittleEndian(span);
                        newCsWord = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4));
                        newFlags = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
                        fastHeaderRead = true;
                    }
                }
            }
        }
        if (!fastHeaderRead)
        {
            if (!TryStackValue(0, out newEip)
                || !TryStackValue(bytes, out newCsWord)
                || !TryStackValue(bytes * 2, out newFlags))
                return false;
        }
        var newCs = (ushort)newCsWord;
        if ((newFlags & 0x20000) != 0)
        {
            if (width != 32 || oldCpl != 0)
                return SetPendingFault(13, "Powrót do V86 wymaga 32-bitowego IRET z CPL 0.");
            if (!TryStackValue(bytes * 3, out var newEsp)
                || !TryStackValue(bytes * 4, out var newSs)
                || !TryStackValue(bytes * 5, out var newEs)
                || !TryStackValue(bytes * 6, out var newDs)
                || !TryStackValue(bytes * 7, out var newFs)
                || !TryStackValue(bytes * 8, out var newGs))
                return false;
            State.EFLAGS = newFlags;
            LoadRealSegment(1, newCs); LoadRealSegment(2, (ushort)newSs);
            LoadRealSegment(0, (ushort)newEs); LoadRealSegment(3, (ushort)newDs);
            LoadRealSegment(4, (ushort)newFs); LoadRealSegment(5, (ushort)newGs);
            State.ESP = newEsp;
            decoder.SetNextEipExact(newEip);
            _extraCycles += _is486 ? 45 : 28;
            return true;
        }
        if ((newCs & 0xFFFC) == 0 || !TryReadDescriptor(newCs, out var code, out var type, out var address)
            || (code.AccessRights & 0x18) != 0x18 || (type & 8) == 0)
            return SetPendingFault(13, "IRET wskazuje nieprawidłowy CS.", SelectorErrorCode(newCs));
        var targetCpl = (byte)(newCs & 3);
        var dpl = (byte)((code.AccessRights >> 5) & 3);
        var conforming = (type & 4) != 0;
        if ((conforming ? dpl > targetCpl : dpl != targetCpl) || targetCpl < oldCpl || newEip > code.Limit)
            return SetPendingFault(13, "IRET narusza uprawnienia lub limit CS.", SelectorErrorCode(newCs));
        if ((code.AccessRights & 0x80) == 0) return SetPendingFault(11, "IRET CS nie jest obecny.", SelectorErrorCode(newCs));
        Cpu80386SegmentCache outerStack = default;
        var outerStackSelector = (ushort)0;
        var outerStackPointer = 0u;
        if (targetCpl > oldCpl)
        {
            if (!TryStackValue(bytes * 3, out outerStackPointer)
                || !TryStackValue(bytes * 4, out var outerStackWord))
                return false;
            outerStackSelector = (ushort)outerStackWord;
            if ((outerStackSelector & 0xFFFC) == 0 || !TryReadDescriptor(outerStackSelector, out outerStack, out var stackType, out _)
                || (outerStack.AccessRights & 0x1A) != 0x12
                || ((outerStack.AccessRights >> 5) & 3) != targetCpl
                || (outerStackSelector & 3) != targetCpl)
                return SetPendingFault(13, "IRET wskazuje nieprawidłowy SS zewnętrznego poziomu.", SelectorErrorCode(outerStackSelector));
            if ((outerStack.AccessRights & 0x80) == 0)
                return SetPendingFault(12, "IRET SS nie jest obecny.", SelectorErrorCode(outerStackSelector));
            if ((stackType & 8) != 0) return SetPendingFault(13, "IRET SS nie jest segmentem danych.", SelectorErrorCode(outerStackSelector));
        }
        var access = (byte)(code.AccessRights | 1);
        if (access != code.AccessRights) LinearBus.Write(address + 5, access);
        State.CS = newCs; State.CsCache = code with { Selector = newCs, AccessRights = access };
        State.ProtectedModeEntryCplZero = false;
        if (targetCpl > oldCpl)
        {
            State.SS = outerStackSelector;
            State.SsCache = outerStack with { Selector = outerStackSelector };
            SetStackPointer(outerStackPointer);
        }
        else SetStackPointer(unchecked(oldSp + bytes * 3));
        var flagMask = width == 32 ? State.EflagsMask : State.EflagsMask & 0xFFFFu;
        var restored = (State.RawEflags & ~flagMask) | (newFlags & flagMask);
        if (oldCpl != 0) restored = (restored & ~0x3000u) | (State.RawEflags & 0x3000u);
        if (oldCpl > oldIopl) restored = (restored & ~0x200u) | (State.RawEflags & 0x200u);
        State.EFLAGS = restored;
        decoder.SetNextEipExact(newEip);
        // Intel i486 Data Sheet Table 10.1 (IRET same=20, inter=36, to V86=60); Intel 80386 PRM Ch. 17 (same=38, inter=82, to V86=60).
        if (targetCpl > oldCpl)
            _extraCycles += _is486 ? 21 : 50;
        else
            _extraCycles += _is486 ? 5 : 6;
        return true;
    }

    private void ReturnProtectedFar(ref Cpu80386Decoder decoder, int width, ushort adjustment)
    {
        var bytes = (uint)(width >> 3);
        var oldCpl = CurrentPrivilegeLevel;
        var oldSp = StackPointer;
        uint StackValue(uint offset) => ReadLinear(CheckedAddress(Cpu80386SegmentRegister.SS, unchecked(oldSp + offset), width), width);
        var targetOffset = StackValue(0);
        var targetSelector = (ushort)StackValue(bytes);
        if ((targetSelector & 0xFFFC) == 0 || !TryReadDescriptor(targetSelector, out var code, out var type, out var codeAddress)
            || (code.AccessRights & 0x18) != 0x18 || (type & 8) == 0)
            throw new Cpu80386FaultException(13, "RETF wskazuje nieprawidłowy CS.", SelectorErrorCode(targetSelector));
        var targetCpl = (byte)(targetSelector & 3);
        var dpl = (byte)((code.AccessRights >> 5) & 3);
        var conforming = (type & 4) != 0;
        if (targetCpl < oldCpl || (conforming ? dpl > targetCpl : dpl != targetCpl) || targetOffset > code.Limit)
            throw new Cpu80386FaultException(13, "RETF narusza prawa lub limit CS.", SelectorErrorCode(targetSelector));
        if ((code.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(11, "RETF CS nie jest obecny.", SelectorErrorCode(targetSelector));

        var newStackSelector = (ushort)0;
        var newStackPointer = 0u;
        Cpu80386SegmentCache newStack = default;
        if (targetCpl > oldCpl)
        {
            var outerFrame = bytes * 2 + adjustment;
            newStackPointer = StackValue(outerFrame);
            newStackSelector = (ushort)StackValue(outerFrame + bytes);
            if ((newStackSelector & 0xFFFC) == 0 || !TryReadDescriptor(newStackSelector, out newStack, out var stackType, out _)
                || (newStack.AccessRights & 0x1A) != 0x12 || ((newStack.AccessRights >> 5) & 3) != targetCpl
                || (newStackSelector & 3) != targetCpl)
                throw new Cpu80386FaultException(13, "RETF wskazuje nieprawidłowy SS.", SelectorErrorCode(newStackSelector));
            if ((newStack.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(12, "RETF SS nie jest obecny.", SelectorErrorCode(newStackSelector));
            if ((stackType & 8) != 0) throw new Cpu80386FaultException(13, "RETF SS nie jest segmentem danych.", SelectorErrorCode(newStackSelector));
        }

        var access = (byte)(code.AccessRights | 1);
        if (access != code.AccessRights) LinearBus.Write(codeAddress + 5, access);
        var normalizedSelector = (ushort)((targetSelector & 0xFFFC) | targetCpl);
        State.CS = normalizedSelector;
        State.CsCache = code with { Selector = normalizedSelector, AccessRights = access };
        State.ProtectedModeEntryCplZero = false;
        if (targetCpl > oldCpl)
        {
            State.SS = newStackSelector; State.SsCache = newStack with { Selector = newStackSelector };
            var mask = State.SsCache.Default32Bit ? uint.MaxValue : 0xFFFFu;
            SetStackPointer(unchecked((newStackPointer + adjustment) & mask));
        }
        else SetStackPointer(unchecked(oldSp + bytes * 2 + adjustment));
        decoder.SetNextEipExact(targetOffset);
    }
}
