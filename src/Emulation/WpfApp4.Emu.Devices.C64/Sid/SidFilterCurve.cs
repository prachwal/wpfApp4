namespace WpfApp4.Emu.Devices.Sid;

/// <summary>Przybliżone krzywe odcięcia filtra dla dwóch wersji SID-a.</summary>
public static class SidFilterCurve
{
    // ponytail: krzywe cutoff są kalibracją modelu, a nie pomiarem konkretnego egzemplarza SID-a.
    /// <summary>Zwraca częstotliwość odcięcia dla 11-bitowej wartości FC.</summary>
    public static double CutoffHz(SidModel model, int fc11)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fc11);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fc11, 2047);
        return model switch
        {
            SidModel.Mos6581 => 220 + Math.Pow(fc11 / 2047d, 2) * 18_000,
            SidModel.Mos8580 => 30 + fc11 * 5.8,
            _ => throw new ArgumentOutOfRangeException(nameof(model)),
        };
    }
}
