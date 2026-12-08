namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>ZX8301 pixel conversion. Timing/contention is not modeled; video is sampled from RAM on frame capture.</summary>
public sealed class Zx8301Video
{
    public const int Width = 512;
    public const int Height = 256;
    public const int BytesPerLine = 128;
    public const uint BaseScreen0 = 0x20000;
    public const uint BaseScreen1 = 0x28000;
    private const uint Black = 0xFF000000;
    private const uint Red = 0xFFFF0000;
    private const uint Green = 0xFF00FF00;
    private const uint Blue = 0xFF0000FF;
    private const uint White = 0xFFFFFFFF;
    private int _framesInFlashHalfPeriod;

    public bool FlashPhase { get; private set; }

    public void AdvanceFrame()
    {
        if (++_framesInFlashHalfPeriod == 25)
        {
            _framesInFlashHalfPeriod = 0;
            FlashPhase = !FlashPhase;
        }
    }

    public void ResetFlashPhase()
    {
        _framesInFlashHalfPeriod = 0;
        FlashPhase = false;
    }

    public Zx8301VideoSnapshot Capture() => new(_framesInFlashHalfPeriod, FlashPhase);
    public void Restore(Zx8301VideoSnapshot snapshot)
    {
        _framesInFlashHalfPeriod = snapshot.FramesInFlashHalfPeriod;
        FlashPhase = snapshot.FlashPhase;
    }

    // perf-reviewed 2026-12-08: fixed-span direct pixel writes; Release best-of-5 verifies zero allocations.
    public void Render(ReadOnlySpan<byte> memory, byte mode, Span<uint> argb)
    {
        if (argb.Length != Width * Height) throw new ArgumentException("Frame buffer must be 512x256 pixels.", nameof(argb));
        uint screenBase = (mode & 0x80) != 0 ? BaseScreen1 : BaseScreen0;
        if ((mode & 0x02) != 0)
        {
            argb.Fill(Black);
            return;
        }

        bool eightColor = (mode & 0x08) != 0;
        for (int line = 0; line < Height; line++)
        {
            int source = (int)screenBase + (line * BytesPerLine);
            int output = line * Width;
            for (int pair = 0; pair < BytesPerLine; pair += 2)
            {
                byte even = memory[source + pair];
                byte odd = memory[source + pair + 1];
                if (!eightColor)
                {
                    for (int bit = 7; bit >= 0; bit--)
                    {
                        int color = (((even >> bit) & 1) << 1) | ((odd >> bit) & 1);
                        argb[output++] = color switch { 1 => Red, 2 => Green, 3 => White, _ => Black };
                    }
                }
                else
                {
                    for (int pixel = 0; pixel < 4; pixel++)
                    {
                        int shift = 6 - (pixel * 2);
                        bool green = ((even >> (shift + 1)) & 1) != 0;
                        bool flash = ((even >> shift) & 1) != 0;
                        bool red = ((odd >> (shift + 1)) & 1) != 0;
                        bool blue = ((odd >> shift) & 1) != 0;
                        if (flash && FlashPhase) { green = !green; red = !red; blue = !blue; }
                        uint color = green ? 0xFF00FF00 : Black;
                        if (red) color |= 0x00FF0000;
                        if (blue) color |= 0x000000FF;
                        argb[output++] = color;
                        argb[output++] = color;
                    }
                }
            }
        }
    }
}

public sealed record Zx8301VideoSnapshot(int FramesInFlashHalfPeriod, bool FlashPhase);
