using System.Numerics;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>ALU, INR/DCR, INX/DCX, DAD, DAA, rotacje oraz CMA/STC/CMC.</summary>
public partial class Intel8080Cpu
{
    private const byte Sign = Intel8080Config.Sign, Zero = Intel8080Config.Zero, AuxiliaryCarry = Intel8080Config.AuxiliaryCarry;
    private const byte Parity = Intel8080Config.Parity, Carry = Intel8080Config.Carry, Fixed = Intel8080Config.FixedFlags;

    /// <summary>Flagi S, Z i P dla każdego bajtu wyniku (parzystość: bit ustawiony przy parzystej liczbie jedynek).</summary>
    // perf-todo: indeksowanie tablicy z kontrolą zakresu; jeśli pomiar pilota pokaże koszt, tablica jako ReadOnlySpan z danych statycznych.
    private static readonly byte[] SzpTable = BuildSzpTable();

    private static byte[] BuildSzpTable()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var flags = 0;
            if ((i & 0x80) != 0) flags |= Sign;
            if (i == 0) flags |= Zero;
            if ((BitOperations.PopCount((uint)i) & 1) == 0) flags |= Parity;
            table[i] = (byte)flags;
        }

        return table;
    }

    private unsafe void ConfigureAlu(OpcodeTable<Intel8080Cpu> table)
    {
        var cycles = Config.OpcodeCycles;

        for (var op = 0x80; op <= 0xBF; op++)
            table.Set((byte)op, (op & 7) == 6 ? &AluM : &AluR, cycles[op]);

        for (var operation = 0; operation < 8; operation++)
        {
            var imm = 0xC6 + (operation << 3);
            table.Set((byte)imm, &AluI, cycles[imm]);
        }

        for (var r = 0; r < 8; r++)
        {
            var inr = 0x04 + (r << 3);
            var dcr = 0x05 + (r << 3);
            table.Set((byte)inr, r == 6 ? &InrM : &InrR, cycles[inr]);
            table.Set((byte)dcr, r == 6 ? &DcrM : &DcrR, cycles[dcr]);
        }

        for (var p = 0; p < 4; p++)
        {
            var inx = 0x03 + (p << 4);
            var dcx = 0x0B + (p << 4);
            var dad = 0x09 + (p << 4);
            table.Set((byte)inx, &Inx, cycles[inx]);
            table.Set((byte)dcx, &Dcx, cycles[dcx]);
            table.Set((byte)dad, &Dad, cycles[dad]);
        }

        table.Set(0x27, &DaaOp, cycles[0x27]);
        table.Set(0x07, &Rlc, cycles[0x07]);
        table.Set(0x0F, &Rrc, cycles[0x0F]);
        table.Set(0x17, &Ral, cycles[0x17]);
        table.Set(0x1F, &Rar, cycles[0x1F]);
        table.Set(0x2F, &Cma, cycles[0x2F]);
        table.Set(0x37, &Stc, cycles[0x37]);
        table.Set(0x3F, &Cmc, cycles[0x3F]);
    }

    /// <summary>ADD, ADC, SUB, SBB, ANA, XRA, ORA, CMP (numer operacji z bitów 3-5 opkodu).</summary>
    internal void Alu(int operation, byte value)
    {
        int a = R.A;
        int carry = Flags & Carry;
        switch (operation)
        {
            case 0:
            case 1:
            {
                var c = operation == 1 ? carry : 0;
                var result = a + value + c;
                Flags = (byte)(SzpTable[(byte)result] | (((a & 15) + (value & 15) + c) > 15 ? AuxiliaryCarry : 0) | (result > 255 ? Carry : 0) | Fixed);
                R.A = (byte)result;
                break;
            }

            case 2:
            case 3:
            case 7:
            {
                var borrow = operation == 3 ? carry : 0;
                var result = a - value - borrow;
                Flags = (byte)(SzpTable[(byte)result] | (((a ^ value ^ result) & 0x10) == 0 ? AuxiliaryCarry : 0) | (result < 0 ? Carry : 0) | Fixed);
                if (operation != 7) R.A = (byte)result;
                break;
            }

            case 4:
                R.A = (byte)(a & value);
                Flags = (byte)(SzpTable[R.A] | (((a | value) & 8) != 0 ? AuxiliaryCarry : 0) | Fixed);
                break;
            case 5:
                R.A = (byte)(a ^ value);
                Flags = (byte)(SzpTable[R.A] | Fixed);
                break;
            default:
                R.A = (byte)(a | value);
                Flags = (byte)(SzpTable[R.A] | Fixed);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Inr(byte x)
    {
        var r = (byte)(x + 1);
        Flags = (byte)((Flags & Carry) | SzpTable[r] | ((x & 15) == 15 ? AuxiliaryCarry : 0) | Fixed);
        return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Dcr(byte x)
    {
        var r = (byte)(x - 1);
        Flags = (byte)((Flags & Carry) | SzpTable[r] | ((r & 15) != 15 ? AuxiliaryCarry : 0) | Fixed);
        return r;
    }

    private static int AluR(Intel8080Cpu c)
    {
        var op = c.Op;
        c.Alu((op >> 3) & 7, c.Reg(op & 7));
        return 0;
    }

    private static int AluM(Intel8080Cpu c)
    {
        c.Alu((c.Op >> 3) & 7, c.Bus.Read(c.HL));
        return 0;
    }

    private static int AluI(Intel8080Cpu c)
    {
        c.Alu((c.Op >> 3) & 7, c.FetchByte());
        return 0;
    }

    private static int InrR(Intel8080Cpu c)
    {
        ref var reg = ref c.Reg((c.Op >> 3) & 7);
        reg = c.Inr(reg);
        return 0;
    }

    private static int DcrR(Intel8080Cpu c)
    {
        ref var reg = ref c.Reg((c.Op >> 3) & 7);
        reg = c.Dcr(reg);
        return 0;
    }

    private static int InrM(Intel8080Cpu c)
    {
        var address = c.HL;
        c.Bus.Write(address, c.Inr(c.Bus.Read(address)));
        return 0;
    }

    private static int DcrM(Intel8080Cpu c)
    {
        var address = c.HL;
        c.Bus.Write(address, c.Dcr(c.Bus.Read(address)));
        return 0;
    }

    private static int Inx(Intel8080Cpu c)
    {
        var pair = (c.Op >> 4) & 3;
        c.SetPair(pair, (ushort)(c.GetPair(pair) + 1));
        return 0;
    }

    private static int Dcx(Intel8080Cpu c)
    {
        var pair = (c.Op >> 4) & 3;
        c.SetPair(pair, (ushort)(c.GetPair(pair) - 1));
        return 0;
    }

    private static int Dad(Intel8080Cpu c)
    {
        var sum = (uint)c.HL + c.GetPair((c.Op >> 4) & 3);
        c.HL = (ushort)sum;
        c.Flags = (byte)((c.Flags & ~Carry) | (sum > 0xFFFF ? Carry : 0));
        return 0;
    }

    private static int DaaOp(Intel8080Cpu c)
    {
        int old = c.R.A;
        var correction = 0;
        var carry = (c.Flags & Carry) != 0;
        if ((old & 15) > 9 || (c.Flags & AuxiliaryCarry) != 0) correction |= 6;
        if (old > 0x99 || carry)
        {
            correction |= 0x60;
            carry = true;
        }

        var sum = old + correction;
        c.R.A = (byte)sum;
        c.Flags = (byte)(SzpTable[c.R.A] | (((old ^ sum ^ correction) & 0x10) != 0 ? AuxiliaryCarry : 0) | (carry ? Carry : 0) | Fixed);
        return 0;
    }

    private static int Rlc(Intel8080Cpu c)
    {
        var a = c.R.A;
        c.Flags = (byte)((c.Flags & ~Carry) | (a >> 7));
        c.R.A = (byte)((a << 1) | (a >> 7));
        return 0;
    }

    private static int Rrc(Intel8080Cpu c)
    {
        var a = c.R.A;
        c.Flags = (byte)((c.Flags & ~Carry) | (a & 1));
        c.R.A = (byte)((a >> 1) | (a << 7));
        return 0;
    }

    private static int Ral(Intel8080Cpu c)
    {
        var a = c.R.A;
        var carry = c.Flags & Carry;
        c.Flags = (byte)((c.Flags & ~Carry) | (a >> 7));
        c.R.A = (byte)((a << 1) | carry);
        return 0;
    }

    private static int Rar(Intel8080Cpu c)
    {
        var a = c.R.A;
        var carry = c.Flags & Carry;
        c.Flags = (byte)((c.Flags & ~Carry) | (a & 1));
        c.R.A = (byte)((a >> 1) | (carry << 7));
        return 0;
    }

    private static int Cma(Intel8080Cpu c)
    {
        c.R.A = (byte)~c.R.A;
        return 0;
    }

    private static int Stc(Intel8080Cpu c)
    {
        c.Flags |= Carry;
        return 0;
    }

    private static int Cmc(Intel8080Cpu c)
    {
        c.Flags ^= Carry;
        return 0;
    }
}
