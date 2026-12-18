namespace WpfApp4.Emu.Devices.V9938;

public sealed partial class V9938
{
    private readonly int[] _sprites = new int[256];
    private readonly byte[] _spriteColors = new byte[256];

    private uint Color(int index)
    {
        int rgb = _palette[index & 15];
        return Rgb((rgb >> 8) & 7, (rgb >> 4) & 7, rgb & 7);
    }

    private static uint Rgb(int r, int g, int b) => 0xFF000000u | (uint)(r * 255 / 7 << 16)
        | (uint)(g * 255 / 7 << 8) | (uint)(b * 255 / 7);

    private byte Fetch(int address) => Vram[Physical(address & 0x1FFFF)];

    // perf-reviewed 2026-12-17: Release, 10 frames best of five, TMS 21.87 ms and V9938 56.18 ms, 0 B each.
    public void RenderLine(Span<uint> frame, int line, bool updateStatus = true)
    {
        if (frame.Length != FrameSize) throw new ArgumentException("Invalid V9938 frame size.", nameof(frame));
        if ((uint)line >= (uint)ScreenHeight) throw new ArgumentOutOfRangeException(nameof(line));
        int top = (FrameHeight - ScreenHeight) / 2;
        uint backdrop = Color(_reg[7] & 15);
        if (line == 0) frame[..(top * FrameWidth)].Fill(backdrop);
        var row = frame.Slice((top + line) * FrameWidth, FrameWidth);
        row.Fill(backdrop);
        if ((_reg[1] & 0x40) != 0)
        {
            int y = (line + _reg[23]) & 255;
            if (Mode is 12 or 16 or 20 or 28) RenderBitmap(row, y);
            else RenderCharacters(row, y);
            if (Mode is not (1 or 9)) RenderSprites(row, line, updateStatus);
        }
        if (line == ScreenHeight - 1) frame[((top + ScreenHeight) * FrameWidth)..].Fill(backdrop);
    }

    private void RenderBitmap(Span<uint> row, int y)
    {
        int mode = Mode;
        int width = mode is 16 or 20 ? 512 : 256;
        int bits = mode == 16 ? 2 : mode == 28 ? 8 : 4;
        int pixelsPerByte = 8 / bits;
        int stride = width / pixelsPerByte;
        int pageMask = mode is 12 or 16 ? 0x60 : 0x20;
        int page = (_reg[2] & pageMask) << 10;
        for (int x = 0; x < width; x++)
        {
            int address = page | (y * stride + x / pixelsPerByte);
            int packed = Fetch(address);
            int shift = 8 - bits * (1 + x % pixelsPerByte);
            int color = (packed >> shift) & ((1 << bits) - 1);
            uint pixel = mode == 28
                ? Rgb((color >> 2) & 7, (color >> 5) & 7, (color & 3) * 7 / 3)
                : Color(color == 0 && (_reg[8] & 0x20) == 0 ? _reg[7] & 15 : color);
            int scale = 512 / width;
            row.Slice(24 + x * scale, scale).Fill(pixel);
        }
    }

    private void RenderCharacters(Span<uint> row, int y)
    {
        int mode = Mode;
        bool text = mode is 1 or 9;
        bool multi = mode == 2;
        bool graphic2 = mode is 4 or 8;
        int columns = mode == 9 ? 80 : text ? 40 : 32;
        int glyphWidth = text ? 6 : 8;
        int scale = mode == 9 ? 1 : 2;
        int left = (FrameWidth - columns * glyphWidth * scale) / 2;
        int name = (_reg[2] & (mode == 9 ? 0x7C : 0x7F)) << 10;
        int pattern = (_reg[4] & 0x3F) << 11;
        int colorTable = ((_reg[3] & (mode == 9 ? 0xF8 : 0xFF)) << 6) | (_reg[10] << 14);
        int rowIndex = (y >> 3) * columns;
        for (int x = 0; x < columns * glyphWidth; x++)
        {
            int code = Fetch(name + rowIndex + x / glyphWidth);
            int color;
            if (text)
            {
                int glyph = Fetch(pattern + code * 8 + (y & 7));
                color = (glyph & (0x80 >> (x % 6))) != 0 ? _reg[7] >> 4 : _reg[7] & 15;
                if (mode == 9)
                {
                    int blink = Fetch((colorTable & ~0x1FF) + (y >> 3) * 10 + (x / 6) / 8);
                    if ((blink & (0x80 >> ((x / 6) & 7))) != 0 && _blinkOn)
                        color = (glyph & (0x80 >> (x % 6))) != 0 ? _reg[12] >> 4 : _reg[12] & 15;
                }
            }
            else if (multi)
            {
                int packed = Fetch(pattern + code * 8 + ((y >> 3) & 3) * 2 + ((y >> 2) & 1));
                color = (x & 4) == 0 ? packed >> 4 : packed & 15;
            }
            else
            {
                int tile = ((y >> 6) << 8) | code;
                int p = graphic2 ? ((_reg[4] & 0x3C) << 11) + ((tile & ((_reg[4] & 3) << 8 | 255)) << 3)
                    : pattern + code * 8;
                int c = graphic2 ? ((_reg[3] & 0x80) << 6) + ((tile & ((_reg[3] & 127) << 3 | 7)) << 3)
                    : colorTable + (code >> 3);
                int glyph = Fetch(p + (y & 7));
                int colors = Fetch(c + (graphic2 ? y & 7 : 0));
                color = (glyph & (0x80 >> (x & 7))) != 0 ? colors >> 4 : colors & 15;
            }
            if (color == 0 && (_reg[8] & 0x20) == 0) color = _reg[7] & 15;
            row.Slice(left + x * scale, scale).Fill(Color(color));
        }
    }

    private void RenderSprites(Span<uint> row, int line, bool updateStatus)
    {
        bool mode2 = Mode is 8 or 12 or 16 or 20 or 28;
        if ((_reg[8] & 2) != 0) return;
        int table = ((_reg[5] & (mode2 ? 0xFC : 0xFF)) << 7) | ((_reg[11] & 3) << 15);
        int pattern = (_reg[6] & 0x3F) << 11;
        int size = (_reg[1] & 2) != 0 ? 16 : 8;
        int magnify = (_reg[1] & 1) != 0 ? 2 : 1;
        Array.Fill(_sprites, -1);
        Array.Clear(_spriteColors);
        int count = 0;
        for (int s = 0; s < 32; s++)
        {
            int a = table + s * 4;
            int sy = Fetch(a);
            if (sy == (mode2 ? 216 : 208)) break;
            int dy = (line - sy - 1) & 255;
            if (dy >= size * magnify) continue;
            if (++count > (mode2 ? 8 : 4))
            {
                if (updateStatus && (_status[0] & 0x40) == 0)
                    _status[0] = (byte)((_status[0] & 0xA0) | 0x40 | s);
                break;
            }
            int sx = Fetch(a + 1);
            int code = Fetch(a + 2);
            int py = dy / magnify;
            int attr = mode2 ? Fetch(table - 512 + s * 16 + py) : Fetch(a + 3);
            if ((attr & 0x80) != 0) sx -= 32;
            for (int x = 0; x < size * magnify; x++)
            {
                int px = x / magnify;
                int pa = pattern + (size == 16 ? (code & 0xFC) * 8 + (px >> 3) * 16 + py : code * 8 + py);
                if ((Fetch(pa) & (0x80 >> (px & 7))) == 0) continue;
                int screenX = sx + x;
                if ((uint)screenX >= 256) continue;
                int color = attr & 15;
                if (_sprites[screenX] >= 0)
                {
                    if (updateStatus && color != 0 && (!mode2 || (attr & 0x60) == 0))
                    {
                        if ((_status[0] & 0x20) == 0)
                        {
                            int collisionX = screenX + 12, collisionY = line + 8;
                            _status[3] = (byte)collisionX; _status[4] = (byte)(0xFE | (collisionX >> 8));
                            _status[5] = (byte)collisionY; _status[6] = (byte)(0xFC | (collisionY >> 8));
                        }
                        _status[0] |= 0x20;
                    }
                    if (mode2 && (attr & 0x40) != 0) _spriteColors[screenX] |= (byte)color;
                }
                else if (color != 0)
                {
                    _sprites[screenX] = s;
                    _spriteColors[screenX] = (byte)color;
                }
            }
        }
        for (int x = 0; x < 256; x++)
            if (_sprites[x] >= 0) row.Slice(24 + x * 2, 2).Fill(Color(_spriteColors[x]));
    }
}
