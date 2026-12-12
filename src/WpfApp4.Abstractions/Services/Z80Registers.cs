using System.Globalization;

namespace WpfApp4.Services;

/// <summary>Register list and summary line of an 8080 or Z80, for the machine debuggers.</summary>
public static class Z80Registers
{
    /// <summary>Names of the 8-bit halves of BC, DE and HL, which the summary line shows as pairs.</summary>
    private static readonly string[] PairHalves = ["B", "C", "D", "E", "H", "L"];

    /// <param name="read">Reads a register by name: PC, SP, A, F, B, C, D, E, H, L and, for a Z80, IX and IY.</param>
    /// <param name="hasIndexRegisters">False for the 8080.</param>
    public static IReadOnlyList<CpuRegisterSnapshot> Read(Func<string, long> read, bool hasIndexRegisters = true)
    {
        ArgumentNullException.ThrowIfNull(read);
        uint Value(string name) => (uint)read(name);
        List<CpuRegisterSnapshot> registers =
        [
            new("PC", Value("PC"), 16),
            new("SP", Value("SP"), 16),
            new("A", Value("A"), 8),
            new("F", Value("F"), 8),
            new("B", Value("B"), 8),
            new("C", Value("C"), 8),
            new("D", Value("D"), 8),
            new("E", Value("E"), 8),
            new("H", Value("H"), 8),
            new("L", Value("L"), 8),
            new("BC", (Value("B") << 8) | Value("C"), 16),
            new("DE", (Value("D") << 8) | Value("E"), 16),
            new("HL", (Value("H") << 8) | Value("L"), 16),
        ];
        if (hasIndexRegisters)
        {
            registers.Add(new("IX", Value("IX"), 16));
            registers.Add(new("IY", Value("IY"), 16));
        }

        return registers;
    }

    /// <summary>
    /// One line summary of the registers. The 8-bit halves of BC, DE and HL are left out because the line then shows
    /// the pairs, which carry the same bits; a monitor with a cell per register reads them from <see cref="Read"/>.
    /// </summary>
    public static string Format(IReadOnlyList<CpuRegisterSnapshot> registers)
    {
        ArgumentNullException.ThrowIfNull(registers);
        return string.Join("  ", registers
            .Where(static r => !PairHalves.Contains(r.Name))
            .Select(r => string.Create(
                CultureInfo.InvariantCulture, $"{r.Name}:${r.Value.ToString(r.BitWidth == 8 ? "X2" : "X4", CultureInfo.InvariantCulture)}")));
    }
}
