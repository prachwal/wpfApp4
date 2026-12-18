namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000SpriteState(byte[] Registers, byte[] PatternRam, ushort[] VideoRegisters, bool Configured,
    ushort[]? GraphicsPalette = null);

/// <summary>Cynthia sprite registers, pattern RAM and video layer control.</summary>
public sealed class X68000SpriteVideo
{
    private readonly byte[] _registers = new byte[0x8000];
    private readonly byte[] _patterns = new byte[0x8000];
    private readonly ushort[] _video = new ushort[3];
    private readonly ushort[] _graphicsPalette = new ushort[256];
    private bool _configured;

    internal bool TryRead(uint address, out byte value)
    {
        if (address is >= 0xE82000 and < 0xE82200)
        {
            ushort color = _graphicsPalette[(address - 0xE82000) >> 1];
            value = (address & 1) == 0 ? (byte)(color >> 8) : (byte)color;
            return true;
        }
        if (address is >= 0xEB0000 and < 0xEB8000) { value = _registers[address - 0xEB0000]; return true; }
        if (address is >= 0xEB8000 and < 0xEC0000) { value = _patterns[address - 0xEB8000]; return true; }
        if (address is >= 0xE82400 and < 0xE83E00)
        {
            int register = VideoRegister(address);
            value = register < 0 ? (byte)0xFF : (address & 1) == 0 ? (byte)(_video[register] >> 8) : (byte)_video[register];
            return true;
        }
        value = 0;
        return false;
    }

    internal bool TryWrite(uint address, byte value)
    {
        if (address is >= 0xE82000 and < 0xE82200)
        {
            int index = (int)((address - 0xE82000) >> 1);
            ushort prior = _graphicsPalette[index];
            _graphicsPalette[index] = (address & 1) == 0 ? (ushort)((prior & 255) | value << 8) : (ushort)((prior & 0xFF00) | value);
            return true;
        }
        if (address is >= 0xEB0000 and < 0xEB8000) { _registers[address - 0xEB0000] = value; return true; }
        if (address is >= 0xEB8000 and < 0xEC0000) { _patterns[address - 0xEB8000] = value; return true; }
        if (address is >= 0xE82400 and < 0xE83E00)
        {
            int register = VideoRegister(address);
            if (register >= 0)
            {
                ushort prior = _video[register];
                _video[register] = (address & 1) == 0 ? (ushort)((prior & 0xFF) | value << 8) : (ushort)((prior & 0xFF00) | value);
                _configured = true;
            }
            return true;
        }
        return false;
    }

    private static int VideoRegister(uint address) => address switch
    {
        >= 0xE82400 and < 0xE82500 => 0,
        >= 0xE82500 and < 0xE82600 => 1,
        >= 0xE82600 and < 0xE82700 => 2,
        _ => -1
    };

    private int Word(int offset) => (_registers[offset] << 8) | _registers[offset + 1];

    // PCG rows store four pixels per word, with the low byte first on the display.
    private int PatternPixel(int code, int x, int y, bool large = true)
    {
        int offset = (large ? code * 128 + (x >= 8 ? 64 : 0) + (y >= 8 ? 32 : 0) : code * 32)
            + (y & 7) * 4 + (((x & 7) ^ 2) >> 1);
        return (_patterns[offset] >> ((x & 1) == 0 ? 4 : 0)) & 15;
    }

    internal void Composite(X68000Bus bus, Span<uint> frame)
    {
        if (!_configured) return;
        ushort layers = _video[2];
        if ((layers & 0x20) == 0) frame.Fill(0xFF000000);
        if (!X68000TextVideo.TryGetActiveWindow(bus.CrtcRegisters, out int left, out int top, out int width, out int height)) return;
        int textPriority = Math.Min((_video[1] >> 10) & 3, 2);
        int spritePriority = Math.Min((_video[1] >> 12) & 3, 2);
        int graphicsPriority = Math.Min((_video[1] >> 8) & 3, 2);
        if ((layers & 0x1F) != 0 && (bus.CrtcRegisters[20] & 0x0800) == 0)
        {
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if ((layers & 0x20) != 0 && textPriority <= graphicsPriority && TextPixel(bus, x, y)) continue;
                if (TryGraphicsPixel(bus, x, y, out ushort color))
                    frame[(top + y) * X68000Profile.Width + left + x] = X68000TextVideo.ToArgb(color);
            }
        }
        if ((layers & 0x40) == 0) return;
        int originX = (Word(0x80C) - 4) * 8 + 1;
        int originY = Word(0x80E) & 0x3FF;
        bool textAbove = (layers & 0x20) != 0 && textPriority <= spritePriority;
        ReadOnlySpan<ushort> palette = bus.TextPalette;
        if ((Word(0x808) & 9) != 0)
        {
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (textAbove && TextPixel(bus, x, y)) continue;
                if (graphicsPriority < spritePriority && TryGraphicsPixel(bus, x, y, out _)) continue;
                if (TryBackground(left + x - originX, top + y - originY, out int pen, out _))
                    frame[(top + y) * X68000Profile.Width + left + x] = X68000TextVideo.ToArgb(palette[pen]);
            }
        }
        for (int priority = 1; priority <= 3; priority++)
        {
            for (int sprite = 127; sprite >= 0; sprite--)
            {
                int reg = sprite * 8;
                if ((Word(reg + 6) & 3) != priority) continue;
                int sx = originX + (Word(reg) & 0x3FF) - 16;
                int sy = originY + (Word(reg + 2) & 0x3FF) - 16;
                int attributes = Word(reg + 4);
                int code = attributes & 255, color = (attributes >> 8) & 15;
                for (int y = Math.Max(top, sy); y < Math.Min(top + height, sy + 16); y++)
                for (int x = Math.Max(left, sx); x < Math.Min(left + width, sx + 16); x++)
                {
                    int px = x - sx, py = y - sy;
                    if ((attributes & 0x4000) != 0) px = 15 - px;
                    if ((attributes & 0x8000) != 0) py = 15 - py;
                    int pen = PatternPixel(code, px, py);
                    if (pen == 0) continue;
                    if (textAbove && TextPixel(bus, x - left, y - top)) continue;
                    if (graphicsPriority < spritePriority && TryGraphicsPixel(bus, x - left, y - top, out _)) continue;
                    if (TryBackground(x - originX, y - originY, out _, out int backgroundPriority) && backgroundPriority >= priority) continue;
                    frame[y * X68000Profile.Width + x] = X68000TextVideo.ToArgb(palette[color * 16 + pen]);
                }
            }
        }
    }

    private bool TryBackground(int x, int y, out int pen, out int priority)
    {
        int control = Word(0x808);
        bool large = (Word(0x810) & 3) != 0;
        int size = large ? 16 : 8;
        for (int layer = 0; layer < 2; layer++)
        {
            if ((control & (layer == 0 ? 1 : 8)) == 0) continue;
            int sx = (x + Word(layer == 0 ? 0x800 : 0x804)) & (size * 64 - 1);
            int sy = (y + Word(layer == 0 ? 0x802 : 0x806)) & (size * 64 - 1);
            bool firstMap = layer == 0 ? (control & 6) == 2 : (control & 0x30) == 0x10;
            int map = firstMap ? 0x6000 : 0x4000;
            int offset = map + ((sy / size) * 64 + sx / size) * 2;
            int attributes = (_patterns[offset] << 8) | _patterns[offset + 1];
            int px = sx & (size - 1), py = sy & (size - 1);
            if ((attributes & 0x4000) != 0) px = size - 1 - px;
            if ((attributes & 0x8000) != 0) py = size - 1 - py;
            int pixel = PatternPixel(attributes & 255, px, py, large);
            if (pixel == 0) continue;
            pen = ((attributes >> 8) & 15) * 16 + pixel;
            priority = 2 - layer;
            return true;
        }
        pen = priority = 0;
        return false;
    }

    private static bool TextPixel(X68000Bus bus, int x, int y)
    {
        ReadOnlySpan<ushort> crtc = bus.CrtcRegisters;
        ReadOnlySpan<byte> ram = bus.Tvram;
        int tx = (x + crtc[10]) & 1023, ty = (y + crtc[11]) & 1023;
        int offset = ty * 128 + (tx >> 3), mask = 0x80 >> (tx & 7);
        return ((ram[offset] | ram[0x20000 + offset] | ram[0x40000 + offset] | ram[0x60000 + offset]) & mask) != 0;
    }

    private bool TryGraphicsPixel(X68000Bus bus, int x, int y, out ushort color)
    {
        ReadOnlySpan<ushort> crtc = bus.CrtcRegisters;
        ReadOnlySpan<byte> ram = bus.Gvram;
        int depth = _video[0] & 3;
        if ((crtc[20] & 0x0400) != 0)
        {
            if ((_video[2] & 0x10) != 0)
            {
                int gx = (x + crtc[12]) & 1023, gy = (y + crtc[13]) & 1023;
                int offset = ((gy & 255) * 1024 + gx) * 2;
                int pen = (((ram[offset] << 8) | ram[offset + 1]) >> ((gy >> 8) * 4)) & 15;
                if (pen != 0) { color = _graphicsPalette[pen]; return true; }
            }
            color = 0;
            return false;
        }
        if (depth == 2) { color = 0; return false; }
        for (int layer = 0; layer < 4; layer++)
        {
            if ((_video[2] & (1 << layer)) == 0) continue;
            int page = (_video[1] >> (layer * 2)) & 3;
            if (depth == 3 && page != 0 || depth == 1 && (page & 1) != 0) continue;
            int gx = (x + crtc[12 + page * 2]) & 511, gy = (y + crtc[13 + page * 2]) & 511;
            int offset = (gy * 512 + gx) * 2;
            int word = (ram[offset] << 8) | ram[offset + 1];
            word = depth == 3 ? word : depth == 1 ? (word >> (page * 4)) & 255 : (word >> (page * 4)) & 15;
            if (word == 0) continue;
            color = depth == 3 && (crtc[20] & 0x0400) == 0 ? (ushort)word : _graphicsPalette[word];
            return true;
        }
        color = 0;
        return false;
    }

    internal void Reset() { Array.Clear(_video); _configured = false; }
    internal X68000SpriteState Capture() => new((byte[])_registers.Clone(), (byte[])_patterns.Clone(), (ushort[])_video.Clone(), _configured,
        (ushort[])_graphicsPalette.Clone());
    internal void Restore(X68000SpriteState? state)
    {
        if (state is null) { Array.Clear(_registers); Array.Clear(_patterns); Array.Clear(_graphicsPalette); Reset(); return; }
        if (state.Registers.Length != _registers.Length || state.PatternRam.Length != _patterns.Length || state.VideoRegisters.Length != 3
            || state.GraphicsPalette is { Length: not 256 })
            throw new ArgumentException("Invalid X68000 sprite state.", nameof(state));
        state.Registers.CopyTo(_registers, 0); state.PatternRam.CopyTo(_patterns, 0); state.VideoRegisters.CopyTo(_video, 0);
        Array.Clear(_graphicsPalette); state.GraphicsPalette?.CopyTo(_graphicsPalette, 0);
        _configured = state.Configured;
    }
}
