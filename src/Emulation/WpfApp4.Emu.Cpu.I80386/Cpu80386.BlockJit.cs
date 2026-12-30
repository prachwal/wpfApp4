using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.I80386;

internal delegate long DecodedBlockJitDelegate(Cpu80386 cpu, int maxCycles);

internal readonly record struct DecodedBlockExecutionResult(int Cycles, int InstructionsCompleted);

/// <summary>Experimental, bounded cache for typed DynamicMethod delegates over validated register-only blocks.</summary>
internal sealed class DecodedBlockJitCache(int capacity, int hotThreshold)
{
    private readonly DecodedBlockCacheKey[] _keys = new DecodedBlockCacheKey[capacity];
    private readonly DecodedBlockJitDelegate?[] _delegates = new DecodedBlockJitDelegate[capacity];
    private readonly DecodedBlockInstruction[][] _blocks = new DecodedBlockInstruction[capacity][];
    private readonly byte[] _counts = new byte[capacity];
    private readonly int[] _hotness = new int[capacity];
    private readonly bool[] _disabled = new bool[capacity];
    private readonly bool[] _valid = new bool[capacity];

    public int Count { get; private set; }
    public int Hits { get; private set; }
    public int Evictions { get; private set; }
    public int ByteMismatches { get; private set; }
    public int Fallbacks { get; private set; }

    public bool TryGetOrCompile(
        in DecodedBlockCacheKey key,
        ReadOnlySpan<byte> mappedCodePage,
        ReadOnlySpan<DecodedBlockInstruction> block,
        out DecodedBlockJitDelegate? jit)
    {
        jit = null;
        if (block.IsEmpty || block.Length > 16)
            return false;

        var slot = (int)(((key.PhysicalPage >> 12) ^ key.LinearPage ^ key.StartEip) & (uint)(_keys.Length - 1));
        if (_valid[slot] && _keys[slot] == key && BlockBytesMatch(mappedCodePage, _blocks[slot].AsSpan(0, _counts[slot])))
        {
            if (_delegates[slot] is { } cached)
            {
                Hits++;
                jit = cached;
                return true;
            }
            if (_disabled[slot])
                return false;
        }
        else
        {
            if (_valid[slot])
            {
                if (_keys[slot] == key) ByteMismatches++;
                Evictions++;
            }
            if (!_valid[slot]) Count++;
            _keys[slot] = key;
            _blocks[slot] = block.ToArray();
            _counts[slot] = (byte)block.Length;
            _hotness[slot] = 0;
            _disabled[slot] = false;
            _delegates[slot] = null;
            _valid[slot] = true;
        }

        if (++_hotness[slot] < hotThreshold)
            return false;
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
        {
            _disabled[slot] = true;
            Fallbacks++;
            return false;
        }

        try
        {
            _delegates[slot] = Cpu80386.TryCompileDecodedBlockJit(_blocks[slot].AsSpan(0, _counts[slot]));
            jit = _delegates[slot];
            return true;
        }
        catch (Exception)
        {
            _disabled[slot] = true;
            Fallbacks++;
            return false;
        }
    }

    private static bool BlockBytesMatch(ReadOnlySpan<byte> mappedCodePage, ReadOnlySpan<DecodedBlockInstruction> block)
    {
        foreach (ref readonly var item in block)
        {
            var instruction = item.Instruction;
            if (item.PageOffset < 0 || item.PageOffset > mappedCodePage.Length - instruction.Length)
                return false;
            for (var index = 0; index < instruction.Length; index++)
                if (mappedCodePage[item.PageOffset + index] != (byte)(instruction.RawBytes >> (index * 8)))
                    return false;
        }
        return true;
    }
}

public sealed partial class Cpu80386
{
    private const BindingFlags JitPrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal DecodedBlockExecutionResult ExecuteDecodedBlockForExperiment(ReadOnlySpan<DecodedBlockInstruction> block, int maxCycles)
    {
        var cycles = 0;
        var completed = 0;
        foreach (ref readonly var item in block)
        {
            if (ShouldStopDecodedBlock(cycles, maxCycles))
                break;
            var instruction = item.Instruction;
            var instructionCycles = ExecuteFast(in instruction, item.Eip);
            if (instructionCycles == 0)
                break;
            CompleteDecodedBlockInstruction(instructionCycles);
            cycles += instructionCycles;
            completed++;
        }
        return new(cycles, completed);
    }

    internal static DecodedBlockJitDelegate TryCompileDecodedBlockJit(ReadOnlySpan<DecodedBlockInstruction> block)
    {
        if (block.IsEmpty || block.Length > 16)
            throw new ArgumentOutOfRangeException(nameof(block));

        var method = new DynamicMethod("Cpu80386RegisterBlock", typeof(long), [typeof(Cpu80386), typeof(int)], typeof(Cpu80386).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        var decoded = il.DeclareLocal(typeof(DecodedInsn));
        var instructionCycles = il.DeclareLocal(typeof(int));
        var totalCycles = il.DeclareLocal(typeof(int));
        var completed = il.DeclareLocal(typeof(int));
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, totalCycles);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, completed);

        var executeFast = typeof(Cpu80386).GetMethod(nameof(ExecuteFast), JitPrivateInstance)!;
        var shouldStop = typeof(Cpu80386).GetMethod(nameof(ShouldStopDecodedBlock), JitPrivateInstance)!;
        var complete = typeof(Cpu80386).GetMethod(nameof(CompleteDecodedBlockInstruction), JitPrivateInstance)!;
        var resultLabels = new List<Label>(block.Length);
        for (var index = 0; index < block.Length; index++)
        {
            var resultLabel = il.DefineLabel();
            resultLabels.Add(resultLabel);
            if (index > 0)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldloc, totalCycles);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, shouldStop);
                il.Emit(OpCodes.Brtrue, resultLabel);
            }

            var instruction = block[index].Instruction;
            EmitDecodedInstruction(il, decoded, in instruction);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloca, decoded);
            EmitInt32(il, unchecked((int)block[index].Eip));
            il.Emit(OpCodes.Call, executeFast);
            il.Emit(OpCodes.Stloc, instructionCycles);
            il.Emit(OpCodes.Ldloc, instructionCycles);
            il.Emit(OpCodes.Brfalse, resultLabel);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, instructionCycles);
            il.Emit(OpCodes.Call, complete);
            il.Emit(OpCodes.Ldloc, totalCycles);
            il.Emit(OpCodes.Ldloc, instructionCycles);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, totalCycles);
            il.Emit(OpCodes.Ldloc, completed);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, completed);
        }

        EmitPackedResult(il, completed, totalCycles);
        il.Emit(OpCodes.Ret);
        foreach (var label in resultLabels)
        {
            il.MarkLabel(label);
            EmitPackedResult(il, completed, totalCycles);
            il.Emit(OpCodes.Ret);
        }
        return method.CreateDelegate<DecodedBlockJitDelegate>();
    }

    private bool ShouldStopDecodedBlock(int cycles, int maxCycles)
        => cycles > 0 && (cycles >= maxCycles || State.PendingNmi || State.Halted
            || (State.PendingMaskableInterrupt && (State.SystemEflags & 0x200u) != 0 && !_interruptShadow));

    private void CompleteDecodedBlockInstruction(int cycles)
    {
        _interruptShadow = false;
        TotalCycles += cycles;
        if (_coprocessorActive) ElapseCoprocessor(cycles);
    }

    private static void EmitDecodedInstruction(ILGenerator il, LocalBuilder local, in DecodedInsn instruction)
    {
        il.Emit(OpCodes.Ldloca, local);
        il.Emit(OpCodes.Initobj, typeof(DecodedInsn));
        EmitField(il, local, nameof(DecodedInsn.RawBytes), unchecked((long)instruction.RawBytes));
        EmitField(il, local, nameof(DecodedInsn.ByteMask), unchecked((long)instruction.ByteMask));
        EmitField(il, local, nameof(DecodedInsn.Disp), unchecked((int)instruction.Disp));
        EmitField(il, local, nameof(DecodedInsn.Imm), unchecked((int)instruction.Imm));
        EmitField(il, local, nameof(DecodedInsn.ModeTag), instruction.ModeTag);
        EmitField(il, local, nameof(DecodedInsn.Length), instruction.Length);
        EmitField(il, local, nameof(DecodedInsn.BaseCycles), instruction.BaseCycles);
        EmitField(il, local, nameof(DecodedInsn.ExecKind), instruction.ExecKind);
        EmitField(il, local, nameof(DecodedInsn.Reg), instruction.Reg);
        EmitField(il, local, nameof(DecodedInsn.RmOrBase), instruction.RmOrBase);
        EmitField(il, local, nameof(DecodedInsn.SibAndSeg), instruction.SibAndSeg);
        EmitField(il, local, nameof(DecodedInsn.Aux), instruction.Aux);
    }

    private static void EmitField(ILGenerator il, LocalBuilder local, string field, int value)
    {
        il.Emit(OpCodes.Ldloca, local);
        EmitInt32(il, value);
        il.Emit(OpCodes.Stfld, typeof(DecodedInsn).GetField(field, BindingFlags.Instance | BindingFlags.Public)!);
    }

    private static void EmitField(ILGenerator il, LocalBuilder local, string field, long value)
    {
        il.Emit(OpCodes.Ldloca, local);
        il.Emit(OpCodes.Ldc_I8, value);
        il.Emit(OpCodes.Stfld, typeof(DecodedInsn).GetField(field, BindingFlags.Instance | BindingFlags.Public)!);
    }

    private static void EmitInt32(ILGenerator il, int value) => il.Emit(OpCodes.Ldc_I4, value);

    private static void EmitPackedResult(ILGenerator il, LocalBuilder completed, LocalBuilder cycles)
    {
        il.Emit(OpCodes.Ldloc, completed);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Ldc_I4, 32);
        il.Emit(OpCodes.Shl);
        il.Emit(OpCodes.Ldloc, cycles);
        il.Emit(OpCodes.Conv_U4);
        il.Emit(OpCodes.Conv_U8);
        il.Emit(OpCodes.Or);
    }
}
