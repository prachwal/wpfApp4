namespace WpfApp4.Emu.Machines.Atari800.Chips;

/// <summary>Cyfrowe przybliżenie fałszywych barw composite Atari.</summary>
public static class AtariCompositeVideo
{
    private static readonly float[] PalArtifactCos = Enumerable.Range(0, 8)
        .Select(static phase => MathF.Cos(phase * 5 * MathF.PI / 4))
        .ToArray();
    private static readonly float[] PalArtifactSin = Enumerable.Range(0, 8)
        .Select(static phase => MathF.Sin(phase * 5 * MathF.PI / 4))
        .ToArray();

    public static void DecodePalFrame(ReadOnlySpan<byte> colorCodes, Span<uint> argb,
        int width, int height, ReadOnlySpan<bool> preserveLowLuminanceBits)
        => DecodePalFrame(colorCodes, argb, width, height, preserveLowLuminanceBits, ReadOnlySpan<bool>.Empty);

    public static void DecodePalFrame(ReadOnlySpan<byte> colorCodes, Span<uint> argb,
        int width, int height, ReadOnlySpan<bool> preserveLowLuminanceBits, ReadOnlySpan<bool> hiresDots)
    {
        var pixelCount = checked(width * height);
        if (width <= 0 || height <= 0 || colorCodes.Length != pixelCount || argb.Length != pixelCount
            || preserveLowLuminanceBits.Length != pixelCount || (!hiresDots.IsEmpty && hiresDots.Length != pixelCount))
            throw new ArgumentException("Bufory klatki PAL muszą mieć zgodny rozmiar.");

        for (var y = 0; y < height; y++)
        {
            var rowStart = y * width;
            var previousRowStart = y == 0 ? rowStart : rowStart - width;
            for (var x = 0; x < width; x++)
            {
                var index = rowStart + x;
                var previousIndex = previousRowStart + x;
                argb[index] = AtariPalette.BlendPalChroma(colorCodes[previousIndex], colorCodes[index],
                    preserveLowLuminanceBits[previousIndex], preserveLowLuminanceBits[index]);
            }
        }

        if (!hiresDots.IsEmpty) DecodePalHiresArtifacting(argb, width, height, hiresDots);
    }

    private static void DecodePalHiresArtifacting(Span<uint> argb, int width, int height, ReadOnlySpan<bool> hiresDots)
    {
        var blockCount = width / 8;
        if (blockCount == 0) return;
        var luminance = new float[width];
        var currentU = new float[blockCount];
        var currentV = new float[blockCount];
        var previousU = new float[blockCount];
        var previousV = new float[blockCount];
        var currentValid = new bool[blockCount];
        var previousValid = new bool[blockCount];

        for (var y = 0; y < height; y++)
        {
            var rowStart = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = rowStart + x;
                var inputColor = argb[index];
                var inputRed = ((inputColor >> 16) & 0xFF) / 255f;
                var inputGreen = ((inputColor >> 8) & 0xFF) / 255f;
                var inputBlue = (inputColor & 0xFF) / 255f;
                luminance[x] = 0.299f * inputRed + 0.587f * inputGreen + 0.114f * inputBlue;
            }

            Array.Clear(currentValid);
            for (var block = 0; block < blockCount; block++)
            {
                var start = block * 8;
                var mean = 0f;
                var valid = true;
                for (var offset = 0; offset < 8; offset++)
                {
                    var index = rowStart + start + offset;
                    valid &= hiresDots[index];
                    mean += luminance[start + offset];
                }

                if (!valid) continue;
                mean /= 8;
                var u = 0f;
                var v = 0f;
                for (var offset = 0; offset < 8; offset++)
                {
                    var sample = luminance[start + offset] - mean;
                    var phase = (start + offset) & 7;
                    u += sample * PalArtifactCos[phase];
                    v += sample * PalArtifactSin[phase];
                }

                u *= 0.25f;
                v *= (y & 1) == 0 ? 0.25f : -0.25f;
                if (u * u + v * v < 0.0004f) continue;
                currentU[block] = u;
                currentV[block] = v;
                currentValid[block] = true;
            }

            for (var block = 0; block < blockCount; block++)
            {
                if (!currentValid[block]) continue;
                var previousIsValid = y == 0 ? currentValid[block] : previousValid[block];
                var previousUValue = y == 0 ? currentU[block] : previousU[block];
                var previousVValue = y == 0 ? currentV[block] : previousV[block];
                var u = (currentU[block] + (previousIsValid ? previousUValue : 0)) * 0.5f;
                var v = (currentV[block] + (previousIsValid ? previousVValue : 0)) * 0.5f;
                var start = block * 8;
                var mean = 0f;
                var baseU = 0f;
                var baseV = 0f;
                for (var offset = 0; offset < 8; offset++)
                {
                    var baseColor = argb[rowStart + start + offset];
                    var baseRed = ((baseColor >> 16) & 0xFF) / 255f;
                    var baseBlue = (baseColor & 0xFF) / 255f;
                    var sampleLuma = luminance[start + offset];
                    mean += sampleLuma;
                    baseU += (baseBlue - sampleLuma) / 2.032f;
                    baseV += (baseRed - sampleLuma) / 1.140f;
                }
                var yValue = mean / 8;
                u += baseU / 8;
                v += baseV / 8;
                var red = yValue + 1.140f * v;
                var green = yValue - 0.395f * u - 0.581f * v;
                var blue = yValue + 2.032f * u;
                var color = 0xFF00_0000 | (uint)ToChannel(red) << 16 | (uint)ToChannel(green) << 8 | ToChannel(blue);
                argb.Slice(rowStart + start, 8).Fill(color);
            }

            (currentU, previousU) = (previousU, currentU);
            (currentV, previousV) = (previousV, currentV);
            (currentValid, previousValid) = (previousValid, currentValid);
        }
    }

    private static byte ToChannel(float value) => (byte)Math.Clamp((int)(value * 255), 0, 255);

    public static void DecodeNtscLine(ReadOnlySpan<byte> colorCodes, ReadOnlySpan<bool> hiresDots, Span<uint> argb, bool xl)
    {
        if (colorCodes.Length != hiresDots.Length || argb.Length != colorCodes.Length)
            throw new ArgumentException("Bufory linii composite muszą mieć jednakową długość.");

        for (var x = 0; x < colorCodes.Length; x++)
            argb[x] = AtariPalette.ToArgb(colorCodes[x]);

        var saturation = xl ? 0.5f : 1f;
        var start = 0;
        while (start <= colorCodes.Length - 4)
        {
            var first = (byte)(colorCodes[start] & 0x0E);
            var second = start + 1 < colorCodes.Length ? (byte)(colorCodes[start + 1] & 0x0E) : first;
            if (!hiresDots[start] || !hiresDots[start + 1] || first == second || !IsAlternatingHiresRun(colorCodes, hiresDots, start, first, second, out var end))
            {
                start++;
                continue;
            }

            var luminance = (byte)((first + second) / 2);
            var artifactHue = (byte)(xl ? 8 : 9);
            var firstHue = (first < second) == ((start & 1) == 0) ? artifactHue : (byte)6;
            var secondHue = firstHue == 6 ? (byte)(xl ? 8 : 9) : (byte)6;
            for (var x = start; x < end; x++)
                argb[x] = ApplyArtifact(((x - start) & 1) == 0 ? firstHue : secondHue, luminance, saturation);
            start = end;
        }
    }

    private static bool IsAlternatingHiresRun(ReadOnlySpan<byte> colorCodes, ReadOnlySpan<bool> hiresDots,
        int start, byte first, byte second, out int end)
    {
        end = start;
        while (end < colorCodes.Length && hiresDots[end]
            && (colorCodes[end] & 0x0E) == ((end - start) % 2 == 0 ? first : second))
            end++;

        return end - start >= 4;
    }

    private static uint ApplyArtifact(byte hue, byte luminance, float saturation)
    {
        var gray = AtariPalette.ToArgb(luminance, preserveLowLuminanceBit: true);
        var color = AtariPalette.ToArgb((byte)((hue << 4) | luminance), preserveLowLuminanceBit: true);
        static byte Mix(uint a, uint b, int shift, float amount)
        {
            var av = (int)((a >> shift) & 0xFF);
            var bv = (int)((b >> shift) & 0xFF);
            return (byte)Math.Clamp((int)(av + (bv - av) * amount), 0, 255);
        }

        return 0xFF00_0000 | (uint)Mix(gray, color, 16, saturation) << 16
            | (uint)Mix(gray, color, 8, saturation) << 8
            | Mix(gray, color, 0, saturation);
    }
}
