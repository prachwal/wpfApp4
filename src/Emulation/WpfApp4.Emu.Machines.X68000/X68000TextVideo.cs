namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Partial four-plane TVRAM renderer with CRTC windows for 768x512 and progressive 512x512 modes.</summary>
public sealed class X68000TextVideo
{
    // perf-reviewed 2026-12-18: default/full-frame Release best-of-five 6.113 -> 5.765 ms / 1024x1024, 0 B; active-window composition is not covered.
    public static void Render(X68000Bus bus, Span<uint> argb)
    {
        ArgumentNullException.ThrowIfNull(bus);
        if (argb.Length != X68000Profile.Width * X68000Profile.Height) throw new ArgumentException("Frame must be 1024x1024 pixels.", nameof(argb));
        ReadOnlySpan<byte> planes = bus.Tvram;
        ReadOnlySpan<ushort> palette = bus.TextPalette;
        ReadOnlySpan<ushort> crtc = bus.CrtcRegisters;
        if (TryGetActiveWindow(crtc, out int left, out int top, out int width, out int height))
        {
            argb.Fill(0xFF00_0000);
            int scrollX = crtc[10] & 0x03FF;
            int scrollY = crtc[11] & 0x03FF;
            for (int y = 0; y < height; y++)
            {
                int sourceY = (y + scrollY) & 0x03FF;
                int sourceRow = sourceY * 128;
                int frameRow = (top + y) * X68000Profile.Width + left;
                for (int x = 0; x < width; x++)
                {
                    int sourceX = (x + scrollX) & 0x03FF;
                    int offset = sourceRow + (sourceX >> 3);
                    int bit = 7 - (sourceX & 7);
                    int index = ((planes[offset] >> bit) & 1)
                        | (((planes[0x20000 + offset] >> bit) & 1) << 1)
                        | (((planes[0x40000 + offset] >> bit) & 1) << 2)
                        | (((planes[0x60000 + offset] >> bit) & 1) << 3);
                    argb[frameRow + x] = ToArgb(palette[index]);
                }
            }
            bus.SpriteVideo.Composite(bus, argb);
            return;
        }

        // Unsupported CRTC modes retain the previous full-TV RAM diagnostic view.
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
        bus.SpriteVideo.Composite(bus, argb);
    }

    internal static bool TryGetActiveWindow(ReadOnlySpan<ushort> crtc, out int left, out int top, out int width, out int height)
    {
        ushort mode = crtc[20];
        int horizontalSize = mode & 0x03;
        if ((mode & 0x10) == 0 || horizontalSize == 3)
        {
            left = top = width = height = 0;
            return false;
        }

        int modeWidth = (horizontalSize + 1) * 256;
        left = crtc[2] * 8 + 1;
        top = crtc[6] + 1;
        int right = crtc[3] * 8;
        int bottom = crtc[7];
        width = Math.Min(modeWidth, right - left + 1);
        height = Math.Min((mode & 0x0C) == 0 ? 256 : 512, bottom - top + 1);
        if (left < 0 || left >= X68000Profile.Width || top < 0 || top >= X68000Profile.Height || width <= 0 || height <= 0)
        {
            left = top = width = height = 0;
            return false;
        }
        width = Math.Min(width, X68000Profile.Width - left);
        height = Math.Min(height, X68000Profile.Height - top);
        return true;
    }

    internal static uint ToArgb(ushort grbi)
    {
        uint intensity = (uint)(grbi & 1);
        uint g = (uint)((grbi >> 11) & 0x1F) * 2 + intensity;
        uint r = (uint)((grbi >> 6) & 0x1F) * 2 + intensity;
        uint b = (uint)((grbi >> 1) & 0x1F) * 2 + intensity;
        return 0xFF00_0000 | (((r << 2) | (r >> 4)) << 16) | (((g << 2) | (g >> 4)) << 8) | ((b << 2) | (b >> 4));
    }
}
