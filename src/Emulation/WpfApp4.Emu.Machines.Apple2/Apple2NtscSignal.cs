namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Active HGR video at four samples per NTSC color-carrier period.</summary>
public static class Apple2NtscSignal
{
    public const int SamplesPerLine = 560;
    public const int PixelsPerLine = SamplesPerLine / 2;

    // A symmetric binomial low-pass at the 7.159 MHz pixel rate has a
    // -3 dB point near 0.55 MHz, close to a narrow-band NTSC receiver.
    private static readonly int[] ChromaWeights = [1, 12, 66, 220, 495, 792, 924, 792, 495, 220, 66, 12, 1];

    public static void DecodeHiResLine(ReadOnlySpan<byte> bytes, Span<uint> pixels, ReadOnlySpan<uint> palette,
        bool previousByteBit6 = false)
    {
        if (pixels.Length < PixelsPerLine || palette.Length != 4)
            throw new ArgumentException("An HGR line requires 280 pixels and four artifact colors.");
        Span<byte> padded = stackalloc byte[SamplesPerLine + 4];
        padded.Clear();
        WriteHiResLine(bytes, padded.Slice(2, SamplesPerLine));
        // The preceding byte's last delayed half-dot survives blanking when
        // the first visible byte selects the half-dot delay (Apple II Circuit Description, fig. 8-29).
        if (previousByteBit6 && (bytes[0] & 0x80) != 0) padded[2] = 1;
        Span<int> chromaI = stackalloc int[PixelsPerLine];
        Span<int> chromaQ = stackalloc int[PixelsPerLine];
        Span<int> luma = stackalloc int[PixelsPerLine];
        for (int x = 0; x < PixelsPerLine; x++)
        {
            int offset = 2 * x + 1;
            int a = padded[offset], b = padded[offset + 1], c = padded[offset + 2], d = padded[offset + 3];
            luma[x] = a + b + c + d;
            chromaI[x] = (x & 1) == 0 ? b + c - a - d : a + d - b - c;
            chromaQ[x] = (x & 1) == 0 ? c + d - a - b : a + b - c - d;
        }
        for (int x = 0; x < PixelsPerLine; x++)
        {
            int i = 0, q = 0;
            for (int tap = 0; tap < ChromaWeights.Length; tap++)
            {
                int sample = x + tap - ChromaWeights.Length / 2;
                if ((uint)sample >= PixelsPerLine) continue;
                i += chromaI[sample] * ChromaWeights[tap];
                q += chromaQ[sample] * ChromaWeights[tap];
            }
            int strength = Math.Abs(i) + Math.Abs(q);
            int gray = luma[x] * 255 / 4;
            if (strength == 0) { pixels[x] = 0xFF000000u | (uint)(gray * 0x010101); continue; }
            uint first = i >= 0 ? palette[0] : palette[1];
            uint second = q >= 0 ? palette[2] : palette[3];
            int wi = Math.Abs(i), wq = Math.Abs(q);
            uint color = 0xFF000000;
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int hue = ((int)((first >> shift) & 255) * wi + (int)((second >> shift) & 255) * wq) / strength;
                int level = luma[x] < 2 ? hue * luma[x] / 2 : hue + (255 - hue) * (luma[x] - 2) / 2;
                int channel = (level * strength + gray * (8192 - strength)) / 8192;
                color |= (uint)channel << shift;
            }
            pixels[x] = color;
        }
    }

    public static int HiResPreviousByteAddress(int line, int pageBase) => pageBase + ((line & 7) << 10)
        + (((line >> 3) & 7) << 7) + (line >> 6) * 40 + (line < 64 ? 127 : -1);

    public static void WriteHiResLine(ReadOnlySpan<byte> bytes, Span<byte> samples)
    {
        if (bytes.Length != 40 || samples.Length < SamplesPerLine)
            throw new ArgumentException("An HGR line requires 40 bytes and 560 samples.");
        samples[..SamplesPerLine].Clear();
        for (int column = 0; column < bytes.Length; column++)
        {
            byte data = bytes[column];
            int delay = data >> 7;
            for (int bit = 0; bit < 7; bit++)
            {
                if ((data & (1 << bit)) == 0) continue;
                int sample = (column * 7 + bit) * 2 + delay;
                samples[sample] = 1;
                if (sample + 1 < SamplesPerLine) samples[sample + 1] = 1;
            }
        }
    }
}
