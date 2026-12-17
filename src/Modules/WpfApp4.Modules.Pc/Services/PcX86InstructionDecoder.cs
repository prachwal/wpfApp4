using System.Globalization;
using Iced.Intel;

namespace WpfApp4.Modules.Pc.Services;

internal static class PcX86InstructionDecoder
{
    internal sealed record Result(List<byte> Bytes, Instruction Instruction, bool Supported);

    public static Result Read(uint address, uint logicalIp, int bitness, int cpuGeneration, bool supportsCpuid, Func<uint, byte> readByte)
    {
        ByteReader reader = new(address, readByte);
        Instruction instruction = Decoder.Create(bitness, reader, logicalIp, DecoderOptions.Loadall286 | DecoderOptions.Loadall386 | DecoderOptions.Cmpxchg486A).Decode();
        if (reader.Bytes.Count == 0) reader.Bytes.Add(readByte(address));
        bool supported = !instruction.IsInvalid && Supports(instruction, reader.Bytes, cpuGeneration, supportsCpuid);
        return new(reader.Bytes, instruction, supported);
    }

    public static string Format(Result result)
    {
        if (!result.Supported)
            return "DB " + string.Join(",", result.Bytes.Select(static b => "$" + b.ToString("X2", CultureInfo.InvariantCulture)));
        IntelFormatter formatter = new();
        formatter.Options.UppercaseAll = true;
        formatter.Options.HexPrefix = "$";
        formatter.Options.HexSuffix = string.Empty;
        formatter.Options.SpaceAfterOperandSeparator = false;
        StringOutput output = new();
        formatter.Format(result.Instruction, output);
        string text = output.ToString();
        if (IsRelativeBranch(result))
        {
            text = text.Replace(" SHORT ", " ", StringComparison.Ordinal).Replace(" NEAR ", " ", StringComparison.Ordinal);
            int separator = text.LastIndexOf(' ');
            string target = result.Instruction.NearBranchTarget.ToString(
                result.Instruction.Op0Kind == OpKind.NearBranch16 ? "X4" : "X8", CultureInfo.InvariantCulture);
            return text[..(separator + 1)] + "$" + target;
        }
        return text;
    }

    public static bool IsRelativeBranch(Result result) =>
        result.Instruction.Op0Kind is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64;

    private static bool Supports(Instruction instruction, List<byte> bytes, int generation, bool supportsCpuid)
    {
        // Operand and address size overrides were introduced with the 386.
        if (generation < 386 && bytes.TakeWhile(static b => b is 0x66 or 0x67 or 0xF0 or 0xF2 or 0xF3 or 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65)
            .Any(static b => b is 0x66 or 0x67 or 0x64 or 0x65))
            return false;
        if (generation < 386 && (instruction.Op0Register is Register.FS or Register.GS || instruction.Op1Register is Register.FS or Register.GS))
            return false;
        foreach (CpuidFeature feature in instruction.CpuidFeatures)
        {
            bool allowed = feature switch
            {
                CpuidFeature.INTEL8086 or CpuidFeature.FPU => true,
                CpuidFeature.INTEL186 => generation >= 186,
                CpuidFeature.INTEL8086_ONLY => generation == 86,
                CpuidFeature.INTEL286 or CpuidFeature.FPU287 => generation >= 286,
                CpuidFeature.INTEL286_ONLY or CpuidFeature.FPU287XL_ONLY => generation == 286,
                CpuidFeature.INTEL386 or CpuidFeature.FPU387 => generation >= 386,
                CpuidFeature.INTEL386_ONLY or CpuidFeature.INTEL386_A0_ONLY or CpuidFeature.FPU387SL_ONLY => generation == 386,
                CpuidFeature.INTEL486 or CpuidFeature.INTEL486_A_ONLY => generation >= 486,
                CpuidFeature.CPUID => supportsCpuid,
                _ => false
            };
            if (!allowed) return false;
        }
        return true;
    }

    private sealed class ByteReader(uint address, Func<uint, byte> readByte) : CodeReader
    {
        public List<byte> Bytes { get; } = [];

        public override int ReadByte()
        {
            if (Bytes.Count >= 15 || (ulong)address + (uint)Bytes.Count > uint.MaxValue) return -1;
            byte value;
            try { value = readByte(address + (uint)Bytes.Count); }
            catch (IndexOutOfRangeException) { return -1; }
            catch (ArgumentOutOfRangeException) { return -1; }
            Bytes.Add(value);
            return value;
        }
    }
}
