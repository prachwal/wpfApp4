namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// NTSC colours of the 2C02 as ARGB: 64 palette entries, and the same 64 for each of the 8 combinations of the
/// emphasis bits of $2001 (bits 5-7). Index with <c>(emphasis &lt;&lt; 6) | colour</c>.
/// </summary>
/// <remarks>
/// Approximate, not a measured or published palette. Source: computed, not copied from a palette file. The model is the composite signal of nesdev wiki "NTSC video"
/// (and "PPU palettes"): per colour a 12-phase square wave between the "low" and "high" voltage of its luma level
/// (hue 0 stays high, hue 13 low, hues 14 and 15 are black), black = 0.312 V, white = 1.100 V, decoded as Y, I, Q with
/// the standard YIQ to RGB matrix. Emphasis attenuates the signal to 0.746 while it is in phase with $C (red bit),
/// $4 (green bit) or $8 (blue bit) ("NTSC video#Color emphasis"). Two decoder constants (phase offset 3.75 of 12
/// and chroma gain 2.0, no gamma) were fitted by script against the FCEUX default palette as the author remembered it
/// (compared from memory, not against a palette file; the result differed by about 14/255 per channel on average, so treat every
/// colour except the pinned ones as approximate). Only $0F (exactly black) and $20/$30 (exactly white) are guaranteed and tested.
/// No palette file is in the repository.
/// To put in docs/emulation/nes/nes.md: this paragraph. The PAL 2C07 uses the same table here (its phase and the red and green
/// emphasis swap are not modelled).
/// </remarks>
public static class NesPalette
{
    private const int Entries = 64;
    private const int HuePhases = 12;
    private const double BlackLevel = 0.312;
    private const double WhiteLevel = 1.100;
    private const double Attenuation = 0.746;
    private const double PhaseOffset = 3.75;
    private const double ChromaGain = 2.0;

    private static readonly double[] LowVoltage = [0.228, 0.312, 0.552, 0.880];
    private static readonly double[] HighVoltage = [0.616, 0.840, 1.100, 1.100];

    // All emphasis variants: 8 x 64 entries, built once; the PPU indexes it directly.
    internal static readonly uint[] Table = Build();

    /// <summary>The 64 colours without emphasis. Approximate (see the remarks of the class); only $0F black and $20/$30 white are exact.</summary>
    public static ReadOnlySpan<uint> Ntsc => Table.AsSpan(0, Entries);

    private static uint[] Build()
    {
        var table = new uint[8 * Entries];
        for (int emphasis = 0; emphasis < 8; emphasis++)
        {
            for (int color = 0; color < Entries; color++)
            {
                table[(emphasis << 6) | color] = Decode(color, emphasis);
            }
        }

        return table;
    }

    private static bool InPhase(int hue, int phase) => (hue + phase) % HuePhases < HuePhases / 2;

    private static uint Decode(int color, int emphasis)
    {
        int hue = color & 0xF;
        int level = (color >> 4) & 3;
        double y = 0, i = 0, q = 0;
        for (int phase = 0; phase < HuePhases; phase++)
        {
            double voltage = hue switch
            {
                0 => HighVoltage[level],
                13 => LowVoltage[level],
                >= 14 => LowVoltage[1],
                _ => InPhase(hue, phase) ? HighVoltage[level] : LowVoltage[level]
            };
            if (((emphasis & 1) != 0 && InPhase(0xC, phase))
                || ((emphasis & 2) != 0 && InPhase(0x4, phase))
                || ((emphasis & 4) != 0 && InPhase(0x8, phase)))
            {
                voltage *= Attenuation;
            }

            double signal = (voltage - BlackLevel) / (WhiteLevel - BlackLevel);
            double angle = Math.PI * (phase + PhaseOffset) / (HuePhases / 2);
            y += signal / HuePhases;
            i += signal * Math.Cos(angle) / HuePhases * ChromaGain;
            q += signal * Math.Sin(angle) / HuePhases * ChromaGain;
        }

        uint r = Channel(y + (0.956 * i) + (0.619 * q));
        uint g = Channel(y - (0.272 * i) - (0.647 * q));
        uint b = Channel(y - (1.106 * i) + (1.703 * q));
        return 0xFF000000u | (r << 16) | (g << 8) | b;
    }

    private static uint Channel(double value) => (uint)Math.Round(255 * Math.Clamp(value, 0.0, 1.0));
}
