using System.Runtime.CompilerServices;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
    private ICoprocessor8087? _coprocessor;
    private Action? _coprocessorErrorHandler;
    private int _coprocessorCycles;
    private bool _coprocessorOperandSize32;
    private bool _coprocessorAlignmentPending;
    private ushort _coprocessorAlignmentSegment;
    private uint _coprocessorAlignmentOffset;
    private int _coprocessorAlignmentWidth;
    private bool _pendingNativeFpuError;
    private bool _coprocessorActive;

    public bool NativeFpuErrorsEnabled => _is486 && (State.CR0 & 0x20u) != 0;

    public void AttachCoprocessor(ICoprocessor8087? coprocessor)
    {
        if (_coprocessor is not null && _coprocessorErrorHandler is not null)
            _coprocessor.UnmaskedErrorRaised -= _coprocessorErrorHandler;
        _coprocessor = coprocessor;
        _coprocessorActive = coprocessor is not null && coprocessor.Busy;
        _coprocessorErrorHandler = null;
        if (coprocessor is not null)
        {
            _coprocessorErrorHandler = () =>
            {
                if (NativeFpuErrorsEnabled) _pendingNativeFpuError = true;
            };
            coprocessor.UnmaskedErrorRaised += _coprocessorErrorHandler;
        }
        State.CR0 = (State.CR0 & ~0x10u) | (_is486 || coprocessor is Fpu80387 ? 0x10u : 0);
    }

    ushort ICoprocessorHost.AX
    {
        get => State.AX;
        set => State.AX = value;
    }

    ushort ICoprocessorHost.CodeSegment => State.CS;
    ushort ICoprocessorHost.InstructionOffset => State.IP;
    uint ICoprocessorHost.InstructionOffset32 => State.EIP;
    bool ICoprocessorHost.OperandSize32 => _coprocessorOperandSize32;

    int ICoprocessorHost.LinearAddress(ushort segment, ushort offset) =>
        ((ICoprocessorHost)this).LinearAddress(segment, (uint)offset);

    int ICoprocessorHost.LinearAddress(ushort segment, uint offset)
    {
        var index = segment == State.ES ? 0 : segment == State.CS ? 1 : segment == State.SS ? 2 :
            segment == State.DS ? 3 : segment == State.FS ? 4 : segment == State.GS ? 5 : -1;
        if (index < 0) throw new Cpu80386FaultException(13, "Nieznany selektor segmentu koprocesora.");
        var register = (Cpu80386SegmentRegister)index;
        var width = 8;
        if (_coprocessorAlignmentPending && segment == _coprocessorAlignmentSegment
            && offset == _coprocessorAlignmentOffset)
        {
            width = _coprocessorAlignmentWidth;
            _coprocessorAlignmentPending = false;
        }
        var linear = CheckedAddress(register, offset, width);
        return unchecked((int)TranslateLinearAddress(linear));
    }

    private void ExecuteCoprocessor(ref Cpu80386Decoder decoder)
    {
        _coprocessorOperandSize32 = decoder.OperandSize32;
        var operand = decoder.DecodeModRm();
        if ((State.CR0 & 0x0C) != 0)
            throw new Cpu80386FaultException(7, "CR0.EM lub CR0.TS blokuje użycie koprocesora.");
        var noWait = decoder.Opcode == 0xDB && operand.ModRm == 0xE2
            || decoder.Opcode == 0xDB && operand.ModRm == 0xE3
            || decoder.Opcode == 0xDF && operand.ModRm == 0xE0
            || !operand.IsRegister && (decoder.Opcode, operand.Reg) is (0xD9, 6 or 7) or (0xDD, 6 or 7);
        if (!noWait && _pendingNativeFpuError && NativeFpuErrorsEnabled)
        {
            _pendingNativeFpuError = false;
            throw new Cpu80386FaultException(16, "Błąd arytmetyczny koprocesora (#MF).");
        }
        if (noWait && (decoder.Opcode == 0xDB && operand.ModRm is 0xE2 or 0xE3 || !operand.IsRegister && decoder.Opcode == 0xDD && operand.Reg == 6))
            _pendingNativeFpuError = false;
        if (_coprocessor is null) return;
        _coprocessorCycles += _coprocessor.DrainBusyCycles();
        var segment = operand.IsRegister ? (ushort)0 : SegmentSelector((int)operand.Segment);
        var rm = operand.IsRegister
            ? new RmOperand(operand.RegisterIndex)
            : new RmOperand(segment, operand.Offset);
        _coprocessorAlignmentSegment = segment;
        _coprocessorAlignmentOffset = operand.Offset;
        _coprocessorAlignmentWidth = _is486 ? CoprocessorMemoryAlignmentWidth((byte)decoder.Opcode, operand.Reg, decoder.OperandSize32) : 8;
        _coprocessorAlignmentPending = !operand.IsRegister;
        _coprocessorActive = true;
        try
        {
            _coprocessor.Execute((byte)decoder.Opcode, operand.ModRm, rm);
        }
        finally
        {
            _coprocessorAlignmentPending = false;
        }
    }

    // Intel i486 Microprocessor Data Sheet (Apr 1989), Table 2.1: x87 operands align by their data format.
    private static int CoprocessorMemoryAlignmentWidth(byte opcode, int reg, bool operandSize32) => opcode switch
    {
        0xD8 => 32,
        0xD9 when reg is 0 or 2 or 3 => 32,
        0xD9 when reg is 4 or 6 => operandSize32 ? 32 : 16,
        0xD9 when reg is 5 or 7 => 16,
        0xDA => 32,
        0xDB when reg is 0 or 1 or 2 or 3 => 32,
        0xDB when reg is 5 or 7 => 80,
        0xDC => 64,
        0xDD when reg is 0 or 2 or 3 => 64,
        0xDD when reg is 4 or 6 => operandSize32 ? 32 : 16,
        0xDD when reg == 7 => 16,
        0xDE => 16,
        0xDF when reg is 0 or 1 or 2 or 3 => 16,
        0xDF when reg is 4 or 6 => 80,
        0xDF when reg is 5 or 7 => 64,
        _ => 8
    };

    // perf-reviewed 2026-12-07: skip virtual _coprocessor.Elapse(cycles) on integer instructions when FPU is idle;
    // combined with 0x66 fast-path, ref readonly segment cache, and lean StepSliceCore: V86 paged 805.0 -> 623.9 ms, non-paged 654.2 -> 572.4 ms.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ElapseCoprocessor(int cycles)
    {
        if (!_coprocessorActive) return;
        ElapseCoprocessorSlow(cycles);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ElapseCoprocessorSlow(int cycles)
    {
        var fpu = _coprocessor;
        if (fpu is null) { _coprocessorActive = false; return; }
        fpu.Elapse(cycles);
        _coprocessorCycles = 0;
        if (!fpu.Busy) _coprocessorActive = false;
    }
}
