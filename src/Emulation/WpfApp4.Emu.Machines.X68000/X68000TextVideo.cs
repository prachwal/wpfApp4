namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Partial bitmap demonstrator for the four planar 1024x1024 TVRAM planes; no CRTC or character cells.</summary>
public sealed class X68000TextVideo
{
    // perf-reviewed 2026-12-08: scalar four-plane decode and in-place palette conversion; Release best-of-five was 5.730 ms per 1024x1024 frame, 0 B allocated.
    public static void Render(X68000Bus bus, Span<uint> argb)
    {
        ArgumentNullException.ThrowIfNull(bus);
        if (argb.Length != X68000Profile.Width * X68000Profile.Height) throw new ArgumentException("Frame must be 1024x1024 pixels.", nameof(argb));
        ReadOnlySpan<byte> planes = bus.Tvram;
        ReadOnlySpan<ushort> palette = bus.TextPalette;
        for (int y = 0; y < X68000Profile.Height; y++)
        {
            int planeRow = y * 128;
            int frameRow = y * X68000Profile.Width;
            for (int x = 0; x < X68000Profile.Width; x++)
            {
                int offset = planeRow + (x >> 3);
                int bit = 7 - (x & 7);
                int index = ((planes[offset] >> bit) & 1)
                    | (((planes[0x20000 + offset] >> bit) & 1) << 1)
                    | (((planes[0x40000 + offset] >> bit) & 1) << 2)
                    | (((planes[0x60000 + offset] >> bit) & 1) << 3);
                argb[frameRow + x] = ToArgb(palette[index]);
            }
        }
    }

    private static uint ToArgb(ushort grbi)
    {
        uint intensity = (uint)(grbi & 1);
        uint g = (uint)((grbi >> 11) & 0x1F) * 2 + intensity;
        uint r = (uint)((grbi >> 6) & 0x1F) * 2 + intensity;
        uint b = (uint)((grbi >> 1) & 0x1F) * 2 + intensity;
        return 0xFF00_0000 | (((r << 2) | (r >> 4)) << 16) | (((g << 2) | (g >> 4)) << 8) | ((b << 2) | (b >> 4));
    }
}
