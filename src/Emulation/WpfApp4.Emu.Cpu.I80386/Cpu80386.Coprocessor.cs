using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
    private ICoprocessor8087? _coprocessor;
    private int _coprocessorCycles;
    private bool _coprocessorOperandSize32;

    public void AttachCoprocessor(ICoprocessor8087? coprocessor)
    {
        _coprocessor = coprocessor;
        State.CR0 = (State.CR0 & ~0x10u) | (coprocessor is Fpu80387 ? 0x10u : 0);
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
        var linear = CheckedAddress(register, offset, 8);
        return unchecked((int)TranslateLinearAddress(linear));
    }

    private void ExecuteCoprocessor(ref Cpu80386Decoder decoder)
    {
        _coprocessorOperandSize32 = decoder.OperandSize32;
        var operand = decoder.DecodeModRm();
        if ((State.CR0 & 0x0C) != 0)
            throw new Cpu80386FaultException(7, "CR0.EM lub CR0.TS blokuje użycie koprocesora.");
        if (_coprocessor is null) return;
        _coprocessorCycles += _coprocessor.DrainBusyCycles();
        var segment = operand.IsRegister ? (ushort)0 : SegmentSelector((int)operand.Segment);
        var rm = operand.IsRegister
            ? new RmOperand(operand.RegisterIndex)
            : new RmOperand(segment, operand.Offset);
        _coprocessor.Execute((byte)decoder.Opcode, operand.ModRm, rm);
    }

    private void ElapseCoprocessor(int cycles)
    {
        if (_coprocessor is not null)
        {
            _coprocessor.Elapse(cycles);
            _coprocessorCycles = 0;
        }
    }
}
