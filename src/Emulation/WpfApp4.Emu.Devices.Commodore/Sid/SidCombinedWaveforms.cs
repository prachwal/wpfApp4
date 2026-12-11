namespace WpfApp4.Emu.Devices.Sid;

/// <summary>
/// Przebiegi łączone SID (trójkąt+piła, trójkąt+prostokąt, piła+prostokąt, wszystkie trzy) jako tablice 12-bitowe.
/// Prawdziwy układ nie robi tu czystego AND: wyjścia selektora przebiegu są połączone rezystorami, więc zerowe bity
/// ściągają w dół sąsiednie linie, a siła zależy od modelu i odległości bitów (opis: README repozytorium
/// libsidplayfp/combined-waveforms, autorzy modelu A. Lankila i L. Nini; próbki układów m.in. kevtris, Trurl, ltx128, reFX-Mike).
/// Tu: własna implementacja tego opisu. Każdy bit wyjściowy to próg (<c>bias</c>) na średniej ważonej wszystkich bitów
/// z wagą 1/(1+d²·distance), uśrednionej z własnym bitem; prostokąt dodaje wejście o sile <c>pulsestrength</c>.
/// Parametry (po cztery przebiegi na model) dopasowano do próbek 29 układów (6581 wg większości egzemplarzy A–U, 8580 wg V):
/// błąd to 8–800 błędnych bitów na 32 768 (górne 8 bitów), a iloczyn bitowy dawał 8 192–15 445.
/// Nie modelujemy: zapisu najwyższego bitu piły do akumulatora (6581) ani zapisu szumu do LFSR; przebiegi z szumem zostają iloczynem.
/// </summary>
internal static class SidCombinedWaveforms
{
    // bias, pulseStrength, topBit, distance, stMix
    private static readonly double[][] Parameters6581 =
    [
        [0.9387, 0.0, 0.0, 1.1546, 0.6919],      // trójkąt+piła
        [0.9030, 2.053, 1.0119, 0.0212, 0.0],    // trójkąt+prostokąt
        [0.9069, 2.144, 0.0, 0.0137, 0.0],       // piła+prostokąt
        [0.9360, 1.3974, 0.0, 0.0473, 0.6509],   // trójkąt+piła+prostokąt
    ];

    private static readonly double[][] Parameters8580 =
    [
        [0.9791, 0.0, 0.9938, 4.6269, 0.9741],
        [0.9106, 2.27, 1.01, 0.1077, 0.0],
        [0.9088, 2.1919, 0.9859, 0.1089, 0.0],
        [0.9775, 2.4239, 0.8571, 0.3872, 0.8444],
    ];

    // [model][wariant]: 0 = T+S, 1 = T+P, 2 = S+P, 3 = T+S+P. Wariant T+P ma 8192 wpisów: bit 12 to znacznik triangle (ring mod).
    private static readonly Lazy<ushort[][][]> Tables = new(Build);

    /// <summary>Czy dany wybór przebiegów (bity 1 trójkąt, 2 piła, 4 prostokąt) ma tablicę (≥ 2 z trzech i bez szumu).</summary>
    public static bool Applies(int selector) => selector is 3 or 5 or 6 or 7;

    /// <summary>
    /// Wartość łączonego przebiegu bez bramki prostokąta (ta jest iloczynem po stronie wywołującego).
    /// <paramref name="saw12"/> to górne 12 bitów akumulatora, <paramref name="triangleMsb"/> bit MSB sterujący XOR trójkąta (z ring mod).
    /// </summary>
    public static ushort Lookup(SidModel model, int selector, int saw12, int triangleMsb)
    {
        var tables = Tables.Value[model == SidModel.Mos8580 ? 1 : 0];
        return selector switch
        {
            3 => tables[0][saw12],
            5 => tables[1][(triangleMsb << 12) | saw12],
            6 => tables[2][saw12],
            _ => tables[3][saw12],
        };
    }

    private static ushort[][][] Build()
    {
        var result = new ushort[2][][];
        for (var model = 0; model < 2; model++)
        {
            var parameters = model == 0 ? Parameters6581 : Parameters8580;
            result[model] =
            [
                BuildTable(parameters[0], triangle: true, saw: true, pulse: false, topBitFromIndex: false),
                BuildTable(parameters[1], triangle: true, saw: false, pulse: true, topBitFromIndex: true),
                BuildTable(parameters[2], triangle: false, saw: true, pulse: true, topBitFromIndex: false),
                BuildTable(parameters[3], triangle: true, saw: true, pulse: true, topBitFromIndex: false),
            ];
        }
        return result;
    }

    private static ushort[] BuildTable(double[] p, bool triangle, bool saw, bool pulse, bool topBitFromIndex)
    {
        var bias = p[0];
        var pulseStrength = p[1];
        var topBit = p[2];
        var distance = p[3];
        var stMix = p[4];

        Span<double> weight = stackalloc double[25];
        for (var i = 0; i <= 12; i++) weight[12 - i] = weight[12 + i] = 1.0 / (1.0 + i * i * distance);

        var table = new ushort[topBitFromIndex ? 8192 : 4096];
        Span<double> bits = stackalloc double[12];
        Span<double> mixed = stackalloc double[12];
        for (var index = 0; index < table.Length; index++)
        {
            var value = index & 0xFFF;
            var top = topBitFromIndex ? (index >> 12) & 1 : (value >> 11) & 1;
            for (var i = 0; i < 12; i++) bits[i] = ((value >> i) & 1) != 0 ? 1.0 : 0.0;

            if (triangle && !saw)
            {
                // Trójkąt: bity przesunięte o jeden w górę, XOR z MSB, najmłodszy uziemiony.
                for (var i = 11; i > 0; i--) bits[i] = top != 0 ? 1.0 - bits[i - 1] : bits[i - 1];
                bits[0] = 0;
            }
            else if (triangle && saw)
            {
                // Piła+trójkąt: XOR trójkąta wyłączony, więc piła zmieszana z własną kopią przesuniętą o jeden bit.
                bits[0] *= stMix;
                for (var i = 1; i < 12; i++) bits[i] = bits[i - 1] * (1.0 - stMix) + bits[i] * stMix;
            }
            bits[11] *= topBit;

            for (var sb = 0; sb < 12; sb++)
            {
                var sum = 0.0;
                var norm = 0.0;
                for (var cb = 0; cb < 12; cb++)
                {
                    var w = weight[sb - cb + 12];
                    sum += bits[cb] * w;
                    norm += w;
                }
                if (pulse)
                {
                    var w = weight[sb];
                    sum += pulseStrength * w;
                    norm += w;
                }
                mixed[sb] = bits[sb] * 0.5 + sum / norm * 0.5;
            }

            var output = 0;
            for (var i = 0; i < 12; i++)
                if (mixed[i] > bias) output |= 1 << i;
            table[index] = (ushort)output;
        }
        return table;
    }
}
