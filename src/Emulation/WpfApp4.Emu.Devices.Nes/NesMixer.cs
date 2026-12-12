namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Non-linear mixer of the 2A03 (nesdev wiki "APU Mixer", the formulas of the detailed approximation):
/// pulse_out = 95.88 / (8128 / (p1 + p2) + 100), tnd_out = 159.79 / (1 / (t / 8227 + n / 12241 + d / 22638) + 100);
/// each is 0 when its inputs are all 0. The pulse part is a table of the 31 possible sums (exact values of the formula);
/// the tnd part has 16 x 16 x 128 inputs, so it is computed (the APU caches it while the inputs do not change).
/// </summary>
public static class NesMixer
{
    private static readonly float[] PulseTable = BuildPulseTable();

    private static float[] BuildPulseTable()
    {
        var table = new float[31];
        for (int sum = 1; sum < table.Length; sum++)
        {
            table[sum] = (float)(95.88 / ((8128.0 / sum) + 100.0));
        }

        return table;
    }

    /// <summary>Both pulse channels: <paramref name="sum"/> is pulse 1 + pulse 2 (0-30).</summary>
    public static float Pulse(int sum) => PulseTable[sum];

    /// <summary>Triangle (0-15), noise (0-15) and DMC (0-127).</summary>
    public static float Tnd(int triangle, int noise, int dmc)
    {
        double sum = (triangle / 8227.0) + (noise / 12241.0) + (dmc / 22638.0);
        return sum == 0 ? 0f : (float)(159.79 / ((1.0 / sum) + 100.0));
    }

    public static float Mix(int pulse1, int pulse2, int triangle, int noise, int dmc) => Pulse(pulse1 + pulse2) + Tnd(triangle, noise, dmc);
}
