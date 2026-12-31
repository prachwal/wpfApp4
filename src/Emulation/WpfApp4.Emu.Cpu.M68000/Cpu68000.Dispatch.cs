using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.M68000;

public partial class Cpu68000
{
    private enum M68kOpGroup : byte
    {
        Fallback = 0,
        Nop = 1,
        Moveq = 2,
        MoveControl = 3,
        ShiftBit = 4,
        Alu = 5,
        AluExtra = 6,
        ControlExtra = 7,
        MoveExtra = 8,
        LineA = 9,
        LineF = 10,
        Extended68020 = 11,
        Group5 = 12,
        Group8ToD = 13,
        Group0 = 14,
        Group4 = 15
    }

    private static readonly byte[] OpcodeKind = BuildDispatchTable();

    // perf-reviewed 2026-12-31 (M68k-01 + M68k20-01): full 64 KB dispatch table (byte[65536]) replacing linear 7-method TryExecute* chain;
    // inlines NOP and MOVEQ directly and skips virtual TryExecuteExtended for non-extended opcodes on 68020/68030.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Execute(ushort opcode) => (M68kOpGroup)OpcodeKind[opcode] switch
    {
        M68kOpGroup.Nop => 4,
        M68kOpGroup.Moveq => ExecuteMoveq(opcode),
        M68kOpGroup.MoveControl => TryExecuteMoveControl(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.ShiftBit => TryExecuteShiftBit(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.Alu => TryExecuteAlu(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.AluExtra => TryExecuteAluExtra(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.ControlExtra => TryExecuteControlExtra(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.MoveExtra => TryExecuteMoveExtra(opcode, out var c) ? c : RaiseIllegal(),
        M68kOpGroup.LineA => RaiseLineA(),
        M68kOpGroup.LineF => RaiseLineF(),
        M68kOpGroup.Extended68020 => ExecuteExtendedOrFallback(opcode),
        M68kOpGroup.Group5 => ExecuteGroup5(opcode),
        M68kOpGroup.Group8ToD => ExecuteGroup8ToD(opcode),
        M68kOpGroup.Group0 => ExecuteGroup0(opcode),
        M68kOpGroup.Group4 => ExecuteGroup4(opcode),
        _ => ExecuteInstruction(opcode)
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ExecuteMoveq(ushort opcode)
    {
        var value = (uint)(int)(sbyte)opcode;
        _dataAddress[(opcode >> 9) & 7] = value;
        SetLogicFlags(value, 4);
        return 4;
    }

    private int RaiseIllegal() { RaiseException(4); return 34; }
    private int RaiseLineA() { RaiseException(10); return 34; }
    private int RaiseLineF() { RaiseException(11); return 34; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ExecuteExtendedOrFallback(ushort opcode)
    {
        if (Is68020 && TryExecuteExtended(opcode, out var cycles20)) return cycles20;
        return ExecuteInstructionCore(opcode);
    }

    private int ExecuteGroup5(ushort opcode)
    {
        if (TryExecuteControlExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        return RaiseIllegal();
    }

    private int ExecuteGroup8ToD(ushort opcode)
    {
        if (TryExecuteMoveExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAlu(opcode, out cycles)) return cycles;
        return RaiseIllegal();
    }

    private int ExecuteGroup0(ushort opcode)
    {
        if (TryExecuteMoveExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAlu(opcode, out cycles)) return cycles;
        if (TryExecuteShiftBit(opcode, out cycles)) return cycles;
        return RaiseIllegal();
    }

    private int ExecuteGroup4(ushort opcode)
    {
        if (TryExecuteMoveExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteMoveControl(opcode, out cycles)) return cycles;
        if (TryExecuteControlExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        return RaiseIllegal();
    }

    private int ExecuteInstruction(ushort opcode)
    {
        if (Is68020 && TryExecuteExtended(opcode, out var cycles20)) return cycles20;
        return ExecuteInstructionCore(opcode);
    }

    private int ExecuteInstructionCore(ushort opcode)
    {
        if (TryExecuteMoveExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteMoveControl(opcode, out cycles)) return cycles;
        if (TryExecuteControlExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAlu(opcode, out cycles)) return cycles;
        if (TryExecuteShiftBit(opcode, out cycles)) return cycles;
        if ((opcode & 0xF000) == 0xA000) return RaiseLineA();
        if ((opcode & 0xF000) == 0xF000) return RaiseLineF();
        return RaiseIllegal();
    }

    private static bool Is68020ExtendedOpcode(ushort opcode)
    {
        if ((opcode & 0xF000) == 0xF000) return true; // 68030 PMMU / FPU, else Line-F
        if ((opcode & 0xFFF8) is 0x49C0 or 0x4808) return true; // EXTB.L, LINK.L
        if (opcode is 0x4E74 or 0x4E7A or 0x4E7B) return true; // RTD, MOVEC
        if ((opcode & 0xF0F8) == 0x50F8 && (opcode & 7) is 2 or 3 or 4) return true; // TRAPcc
        if ((opcode & 0xF1C0) == 0x4100) return true; // CHK.L
        if ((opcode & 0xFFC0) is 0x4C00 or 0x4C40) return true; // MULU/S.L, DIVU/S.L
        if ((opcode & 0xF9C0) == 0x00C0 && ((opcode >> 9) & 3) is 0 or 1 or 2) return true; // CHK2 / CMP2
        if ((opcode & 0xF9C0) == 0x08C0 && ((opcode >> 9) & 3) is 1 or 2 or 3) return true; // CAS
        if ((opcode & 0xF1F0) is 0x8140 or 0x8180) return true; // PACK / UNPK
        return false;
    }

    private static byte[] BuildDispatchTable()
    {
        var table = new byte[ushort.MaxValue + 1];
        for (var i = 0; i <= ushort.MaxValue; i++)
        {
            var opcode = (ushort)i;
            M68kOpGroup group;
            if (opcode == 0x4E71)
                group = M68kOpGroup.Nop;
            else if (Is68020ExtendedOpcode(opcode))
                group = M68kOpGroup.Extended68020;
            else if ((opcode & 0xF100) == 0x7000)
                group = M68kOpGroup.Moveq;
            else
            {
                group = (opcode >> 12) switch
                {
                    1 or 2 or 3 => M68kOpGroup.MoveControl,
                    0xE => M68kOpGroup.ShiftBit,
                    0xA => M68kOpGroup.LineA,
                    0xF => M68kOpGroup.LineF,
                    0x6 => M68kOpGroup.MoveControl, // Bcc / BRA / BSR
                    0x5 => M68kOpGroup.Group5,   // DBcc / Scc / ADDQ / SUBQ
                    0x8 or 0x9 or 0xB or 0xC or 0xD => M68kOpGroup.Group8ToD,
                    0x0 => M68kOpGroup.Group0,
                    0x4 => M68kOpGroup.Group4,
                    _ => M68kOpGroup.Fallback
                };
            }
            table[i] = (byte)group;
        }
        return table;
    }
}
