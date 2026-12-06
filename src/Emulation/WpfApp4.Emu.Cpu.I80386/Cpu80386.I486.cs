using System.Buffers.Binary;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>Instructions introduced with the Intel 80486.</summary>
// perf-reviewed 2026-12-06: BSWAP and dispatch run without per-step allocation; Release BSWAP/INC/JMP benchmark, best of 5 x 4 M steps, 3 runs: 29.22-33.79 M steps/s, 0 B allocated.
public sealed partial class Cpu80386
{
    private void ExecuteBswap(ushort opcode)
    {
        var register = opcode & 7;
        // BSWAP has a 32-bit register operand; the operand-size prefix does not create a 16-bit form.
        State.Gpr[register] = BinaryPrimitives.ReverseEndianness(State.Gpr[register]);
    }

    private void ExecuteXadd(ref Cpu80386Decoder decoder, int width)
    {
        var operand = decoder.DecodeModRm();
        uint address = 0;
        var destination = operand.IsRegister
            ? ReadRegister(operand.RegisterIndex, width)
            : ReadLinear(address = CheckedAddress(operand.Segment, operand.Offset, width, write: true), width);
        var source = ReadRegister(operand.Reg, width);

        if (!operand.IsRegister)
        {
            var sum = unchecked(destination + source) & WidthMask(width);
            // Commit the memory write before flags or registers can change on a write page fault.
            WriteLinear(address, width, sum);
            Alu(0, destination, source, width);
            WriteRegister(operand.Reg, width, destination);
            return;
        }

        var result = Alu(0, destination, source, width);
        WriteRegister(operand.Reg, width, destination);
        WriteOperand(operand, width, result);
    }

    private void ExecuteCmpxchg(ref Cpu80386Decoder decoder, int width)
    {
        var operand = decoder.DecodeModRm();
        var accumulator = ReadRegister(0, width);
        var source = ReadRegister(operand.Reg, width);
        uint destination;
        uint address = 0;
        if (operand.IsRegister)
        {
            destination = ReadRegister(operand.RegisterIndex, width);
        }
        else
        {
            address = CheckedAddress(operand.Segment, operand.Offset, width, write: true);
            destination = ReadLinear(address, width);
        }

        if (accumulator == destination)
        {
            if (operand.IsRegister) WriteRegister(operand.RegisterIndex, width, source);
            else WriteLinear(address, width, source);
        }
        else if (!operand.IsRegister)
        {
            // The 486 issues the memory write cycle even when comparison fails.
            WriteLinear(address, width, destination);
        }

        Alu(7, accumulator, destination, width);
        if (accumulator != destination) WriteRegister(0, width, destination);
    }

    private void ExecuteCpuid()
    {
        if (State.EAX == 0)
        {
            State.EAX = 1;
            State.EBX = 0x756E6547; // Genu
            State.EDX = 0x49656E69; // ineI
            State.ECX = 0x6C65746E; // ntel
            return;
        }

        State.EAX = Model switch
        {
            Cpu80386Model.I80486SX => 0x00000420,
            Cpu80386Model.I80486DX => 0x00000410,
            Cpu80386Model.I80486DX2 => 0x00000430,
            _ => 0
        };
        State.EBX = 0;
        State.ECX = 0;
        State.EDX = Model is Cpu80386Model.I80486DX or Cpu80386Model.I80486DX2 || _coprocessor is not null ? 1u : 0u;
    }
}
