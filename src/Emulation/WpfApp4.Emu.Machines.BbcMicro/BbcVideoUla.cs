using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcVideoUlaState(byte Control, byte[] Palette);

/// <summary>
/// Acorn BBC Micro Video ULA (0xFE20 control, 0xFE21 16-entry palette) and 640x256 ARGB renderer
/// supporting CRTC 6545 1/2/4-bpp graphics modes and SAA5050 Mode 7 40x25 Teletext.
/// </summary>
public sealed class BbcVideoUla
{
    public const int FrameWidth = 640;
    public const int FrameHeight = 256;
    public const int FrameSize = FrameWidth * FrameHeight;
    public const int Mode7Columns = 40;
    public const int Mode7Rows = 25;
    public const int Mode7BaseAddress = 0x7C00;

    // Physical BBC Micro 3-bit RGB colours (bit 0 = Red, bit 1 = Green, bit 2 = Blue)
    private static readonly uint[] PhysicalPalette =
    [
        0xFF000000, // 0: Black
        0xFFFF0000, // 1: Red
        0xFF00FF00, // 2: Green
        0xFFFFFF00, // 3: Yellow
        0xFF0000FF, // 4: Blue
        0xFFFF00FF, // 5: Magenta
        0xFF00FFFF, // 6: Cyan
        0xFFFFFFFF  // 7: White
    ];

    // Compact 5x7 font bitmaps for ASCII 0x20..0x7E (5 columns x 7 rows packed into 35 bits: row 0 in bits 0..4, etc.)
    private static readonly ulong[] Font5x7 = BuildFont5x7();

    private readonly byte[] _palette = new byte[16];
    private byte _control;

    public BbcVideoUla()
    {
        Reset();
    }

    public byte Control => _control;
    public bool IsTeletextMode => (_control & 0x02) != 0;
    public bool IsHighClockRate => (_control & 0x10) != 0;
    public bool FlashSelect => (_control & 0x01) != 0;

    public void Reset()
    {
        _control = 0x4B; // Power-on friendly default (Mode 7 teletext); OS reprograms via 0xFE20
        // Default logical-to-physical palette mapping (1bpp: 0=black, 8=white; 2bpp: 0,2,8,10; 4bpp: 0..15)
        for (int i = 0; i < 16; i++)
        {
            _palette[i] = i switch
            {
                0 => 0,
                2 => 1,
                8 => 7,
                10 => 3,
                _ => (byte)(i & 0x07)
            };
        }
    }

    public void WriteControl(byte value) => _control = value;

    public void WritePalette(byte value)
    {
        int logical = (value >> 4) & 0x0F;
        // Hardware inverts the lower 4 bits: physical = (~value) & 0x0F
        byte physical = (byte)((~value) & 0x0F);
        _palette[logical] = physical;
    }

    public byte GetPhysicalColour(int logical) => _palette[logical & 0x0F];

    public BbcVideoUlaState Capture() => new(_control, (byte[])_palette.Clone());

    public void Restore(BbcVideoUlaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Palette is null || state.Palette.Length != 16)
        {
            throw new ArgumentException("BBC Video ULA palette must contain 16 entries.", nameof(state));
        }

        _control = state.Control;
        state.Palette.CopyTo(_palette, 0);
    }

    // perf-reviewed 2026-12-19: zero-allocation scanline/cell rendering using stack/fixed tables.
    public void RenderFrame(ReadOnlySpan<byte> ram, Crtc6545 crtc, int screenWrapBase, Span<uint> argb, bool flashPhase)
    {
        if (argb.Length < FrameSize)
        {
            return;
        }

        if (IsTeletextMode)
        {
            RenderMode7(ram, crtc, argb, flashPhase);
        }
        else
        {
            RenderBitmap(ram, crtc, screenWrapBase, argb);
        }
    }

    private uint ResolvePaletteColour(int logical)
    {
        byte physical = _palette[logical & 0x0F];
        int colourIndex = physical & 0x07;
        // Bit 3 is the flash attribute: when set, toggle to inverted colour if Control bit 0 is set
        if ((physical & 0x08) != 0 && FlashSelect)
        {
            colourIndex ^= 0x07;
        }
        return PhysicalPalette[colourIndex];
    }

    private void RenderBitmap(ReadOnlySpan<byte> ram, Crtc6545 crtc, int screenWrapBase, Span<uint> argb)
    {
        argb[..FrameSize].Fill(0xFF000000);

        int cols = crtc.DisplayedColumns;
        int rows = crtc.DisplayedRows;
        int scanlinesPerRow = crtc.RasterLinesPerRow;
        if (cols <= 0 || rows <= 0 || scanlinesPerRow <= 0)
        {
            return;
        }

        int bpp = GetBitsPerPixel(_control);
        int pixelsPerByte = 8 / bpp;
        int sourceWidth = cols * pixelsPerByte;
        int hScale = Math.Max(1, FrameWidth / Math.Max(1, sourceWidth));
        int vScale = (rows * scanlinesPerRow <= FrameHeight / 2) ? 2 : 1;

        ushort startAddress = crtc.StartAddress;
        int wrapSpan = Math.Max(1, 0x8000 - screenWrapBase);

        int y = 0;
        for (int row = 0; row < rows && y < FrameHeight; row++)
        {
            int rowBaseMa = (startAddress + row * cols) & 0x3FFF;
            for (int raster = 0; raster < scanlinesPerRow && y < FrameHeight; raster++)
            {
                bool blankRaster = (raster & 0x08) != 0;
                int rowOffset = y * FrameWidth;

                if (!blankRaster)
                {
                    int x = 0;
                    for (int col = 0; col < cols && x < FrameWidth; col++)
                    {
                        int ma = (rowBaseMa + col) & 0x3FFF;
                        int byteAddr = (ma << 3) | (raster & 0x07);
                        if (byteAddr >= 0x8000)
                        {
                            byteAddr = screenWrapBase + ((byteAddr - 0x8000) % wrapSpan);
                        }

                        byte data = (uint)byteAddr < (uint)ram.Length ? ram[byteAddr] : (byte)0;

                        if (bpp == 1)
                        {
                            for (int p = 0; p < 8 && x < FrameWidth; p++)
                            {
                                int logical = ((data >> (7 - p)) & 1) << 3;
                                uint color = ResolvePaletteColour(logical);
                                for (int s = 0; s < hScale && x < FrameWidth; s++)
                                {
                                    argb[rowOffset + x++] = color;
                                }
                            }
                        }
                        else if (bpp == 2)
                        {
                            for (int p = 0; p < 4 && x < FrameWidth; p++)
                            {
                                int logical = (((data >> (7 - p)) & 1) << 3) | (((data >> (3 - p)) & 1) << 1);
                                uint color = ResolvePaletteColour(logical);
                                for (int s = 0; s < hScale && x < FrameWidth; s++)
                                {
                                    argb[rowOffset + x++] = color;
                                }
                            }
                        }
                        else // 4 bpp
                        {
                            for (int p = 0; p < 2 && x < FrameWidth; p++)
                            {
                                int logical = (((data >> (7 - p)) & 1) << 3)
                                    | (((data >> (5 - p)) & 1) << 2)
                                    | (((data >> (3 - p)) & 1) << 1)
                                    | ((data >> (1 - p)) & 1);
                                uint color = ResolvePaletteColour(logical);
                                for (int s = 0; s < hScale && x < FrameWidth; s++)
                                {
                                    argb[rowOffset + x++] = color;
                                }
                            }
                        }
                    }
                }

                if (vScale == 2 && y + 1 < FrameHeight)
                {
                    argb.Slice(rowOffset, FrameWidth).CopyTo(argb.Slice((y + 1) * FrameWidth, FrameWidth));
                }

                y += vScale;
            }
        }
    }

    private static int GetBitsPerPixel(byte control)
    {
        int charsPerLineCode = (control >> 2) & 0x03;
        bool highClock = (control & 0x10) != 0;
        if (highClock)
        {
            return charsPerLineCode switch
            {
                3 => 1, // Mode 0, 3 (80 bytes/row)
                2 => 2, // Mode 1 (80 bytes/row -> 40 chars)
                1 => 4, // Mode 2 (80 bytes/row -> 20 chars)
                _ => 4
            };
        }

        return charsPerLineCode switch
        {
            2 => 1, // Mode 4, 6 (40 bytes/row)
            1 => 2, // Mode 5 (40 bytes/row)
            0 => 4,
            _ => 1
        };
    }

    private static void RenderMode7(ReadOnlySpan<byte> ram, Crtc6545 crtc, Span<uint> argb, bool flashPhase)
    {
        argb[..FrameSize].Fill(0xFF000000);

        const int cellWidth = 16;  // 40 * 16 = 640
        const int cellHeight = 10; // 25 * 10 = 250 (top margin = 3)
        const int topMargin = 3;

        int startOffset = crtc.StartAddress & 0x03FF;
        bool doubleHeightSecondRow = false;

        for (int row = 0; row < Mode7Rows; row++)
        {
            int fgIndex = 7;
            int bgIndex = 0;
            bool graphicsMode = false;
            bool separatedGraphics = false;
            bool flash = false;
            bool conceal = false;
            bool holdGraphics = false;
            bool doubleHeight = false;
            bool rowHadDoubleHeight = false;
            byte heldMosaic = 0x20;

            for (int col = 0; col < Mode7Columns; col++)
            {
                int memOffset = (startOffset + row * Mode7Columns + col) & 0x03FF;
                int addr = Mode7BaseAddress + memOffset;
                byte ch = (uint)addr < (uint)ram.Length ? (byte)(ram[addr] & 0x7F) : (byte)0x20;

                if (ch < 0x20)
                {
                    switch (ch)
                    {
                        case >= 0x01 and <= 0x07:
                            fgIndex = ch;
                            graphicsMode = false;
                            conceal = false;
                            heldMosaic = 0x20;
                            break;
                        case 0x08:
                            flash = true;
                            break;
                        case 0x09:
                            flash = false;
                            break;
                        case 0x0C:
                            doubleHeight = false;
                            break;
                        case 0x0D:
                            doubleHeight = true;
                            rowHadDoubleHeight = true;
                            break;
                        case >= 0x11 and <= 0x17:
                            fgIndex = ch - 0x10;
                            graphicsMode = true;
                            conceal = false;
                            break;
                        case 0x18:
                            conceal = true;
                            break;
                        case 0x19:
                            separatedGraphics = false;
                            break;
                        case 0x1A:
                            separatedGraphics = true;
                            break;
                        case 0x1C:
                            bgIndex = 0;
                            break;
                        case 0x1D:
                            bgIndex = fgIndex;
                            break;
                        case 0x1E:
                            holdGraphics = true;
                            break;
                        case 0x1F:
                            holdGraphics = false;
                            break;
                    }

                    byte displayByte = (holdGraphics && graphicsMode) ? heldMosaic : (byte)0x20;
                    DrawMode7Cell(argb, col * cellWidth, topMargin + row * cellHeight, displayByte,
                        PhysicalPalette[fgIndex], PhysicalPalette[bgIndex],
                        graphicsMode, separatedGraphics, conceal || (flash && flashPhase),
                        doubleHeight, doubleHeightSecondRow);
                }
                else
                {
                    if (graphicsMode && ((ch & 0x20) != 0))
                    {
                        heldMosaic = ch;
                    }

                    DrawMode7Cell(argb, col * cellWidth, topMargin + row * cellHeight, ch,
                        PhysicalPalette[fgIndex], PhysicalPalette[bgIndex],
                        graphicsMode, separatedGraphics, conceal || (flash && flashPhase),
                        doubleHeight, doubleHeightSecondRow);
                }
            }

            doubleHeightSecondRow = !doubleHeightSecondRow && rowHadDoubleHeight;
        }
    }

    private static void DrawMode7Cell(
        Span<uint> argb,
        int cellX,
        int cellY,
        byte ch,
        uint fg,
        uint bg,
        bool graphicsMode,
        bool separatedGraphics,
        bool blankForeground,
        bool doubleHeight,
        bool doubleHeightSecondRow)
    {
        if (doubleHeightSecondRow && !doubleHeight)
        {
            blankForeground = true;
        }

        if (graphicsMode && ((ch & 0x20) != 0))
        {
            // Sixel mosaic character: bits 0,1 (top), 2,3 (middle), 4,6 (bottom)
            for (int py = 0; py < 10; py++)
            {
                int srcPy = doubleHeight ? (doubleHeightSecondRow ? 5 + (py / 2) : py / 2) : py;
                int sixelRow = srcPy < 3 ? 0 : srcPy < 7 ? 1 : 2;
                bool leftOn = !blankForeground && (sixelRow switch
                {
                    0 => (ch & 0x01) != 0,
                    1 => (ch & 0x04) != 0,
                    _ => (ch & 0x10) != 0
                });
                bool rightOn = !blankForeground && (sixelRow switch
                {
                    0 => (ch & 0x02) != 0,
                    1 => (ch & 0x08) != 0,
                    _ => (ch & 0x40) != 0
                });

                if (separatedGraphics && (srcPy is 2 or 6 or 9))
                {
                    leftOn = false;
                    rightOn = false;
                }

                int rowOffset = (cellY + py) * FrameWidth + cellX;
                for (int px = 0; px < 16; px++)
                {
                    bool on = px < 8 ? leftOn : rightOn;
                    if (separatedGraphics && (px is 0 or 7 or 8 or 15))
                    {
                        on = false;
                    }
                    argb[rowOffset + px] = on ? fg : bg;
                }
            }
            return;
        }

        int glyphIndex = ch is >= 0x20 and <= 0x7E ? ch - 0x20 : 0;
        ulong glyph = Font5x7[glyphIndex];

        for (int py = 0; py < 10; py++)
        {
            int srcRow = doubleHeight ? (doubleHeightSecondRow ? 5 + (py / 2) : py / 2) : py;
            int glyphRow = srcRow - 1; // 1-pixel top padding, rows 0..6 in 1..7, 2-pixel bottom descender space
            int rowOffset = (cellY + py) * FrameWidth + cellX;

            for (int px = 0; px < 16; px++)
            {
                bool on = false;
                if (!blankForeground && (uint)glyphRow < 7u)
                {
                    int gx = (px - 3) / 2; // 5 glyph columns stretched 2x horizontally, centered in 16px
                    if (px >= 3 && (uint)gx < 5u)
                    {
                        on = ((glyph >> (glyphRow * 5 + gx)) & 1UL) != 0;
                    }
                }
                argb[rowOffset + px] = on ? fg : bg;
            }
        }
    }

    private static ulong[] BuildFont5x7()
    {
        ulong[] table = new ulong[95];
        static ulong Pack(byte r0, byte r1, byte r2, byte r3, byte r4, byte r5, byte r6) =>
            (ulong)r0 | ((ulong)r1 << 5) | ((ulong)r2 << 10) | ((ulong)r3 << 15) | ((ulong)r4 << 20) | ((ulong)r5 << 25) | ((ulong)r6 << 30);

        // Compact 5x7 font (each row is 5 bits, bit 0 = leftmost pixel, bit 4 = rightmost pixel)
        static byte B(string s)
        {
            byte v = 0;
            for (int i = 0; i < 5; i++)
            {
                if (s[i] != '.') v |= (byte)(1 << i);
            }
            return v;
        }

        void Set(char c, string r0, string r1, string r2, string r3, string r4, string r5, string r6) =>
            table[c - 0x20] = Pack(B(r0), B(r1), B(r2), B(r3), B(r4), B(r5), B(r6));

        Set(' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
        Set('!', "..#..", "..#..", "..#..", "..#..", ".....", "..#..", ".....");
        Set('"', ".#.#.", ".#.#.", ".....", ".....", ".....", ".....", ".....");
        Set('#', ".#.#.", "#####", ".#.#.", ".#.#.", "#####", ".#.#.", ".....");
        Set('$', "..#..", ".####", "#.#..", ".###.", "..#.#", "####.", "..#..");
        Set('%', "##...", "##..#", "...#.", "..#..", ".#...", "#..##", "...##");
        Set('&', ".##..", "#..#.", "#.#..", ".#...", "#.#.#", "#..#.", ".##.#");
        Set('\'', "..#..", "..#..", ".#...", ".....", ".....", ".....", ".....");
        Set('(', "...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#.");
        Set(')', ".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#...");
        Set('*', ".....", ".#.#.", "..#..", "#####", "..#..", ".#.#.", ".....");
        Set('+', ".....", "..#..", "..#..", "#####", "..#..", "..#..", ".....");
        Set(',', ".....", ".....", ".....", ".....", "..#..", "..#..", ".#...");
        Set('-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
        Set('.', ".....", ".....", ".....", ".....", ".....", "..#..", ".....");
        Set('/', "....#", "...#.", "...#.", "..#..", ".#...", ".#...", "#....");
        Set('0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
        Set('1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Set('2', ".###.", "#...#", "....#", "..##.", ".#...", "#....", "#####");
        Set('3', "####.", "....#", "....#", ".###.", "....#", "....#", "####.");
        Set('4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
        Set('5', "#####", "#....", "####.", "....#", "....#", "#...#", ".###.");
        Set('6', "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###.");
        Set('7', "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
        Set('8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
        Set('9', ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##..");
        Set(':', ".....", "..#..", ".....", ".....", ".....", "..#..", ".....");
        Set(';', ".....", "..#..", ".....", ".....", "..#..", "..#..", ".#...");
        Set('<', "...#.", "..#..", ".#...", "#....", ".#...", "..#..", "...#.");
        Set('=', ".....", ".....", "#####", ".....", "#####", ".....", ".....");
        Set('>', ".#...", "..#..", "...#.", "....#", "...#.", "..#..", ".#...");
        Set('?', ".###.", "#...#", "....#", "..##.", "..#..", ".....", "..#..");
        Set('@', ".###.", "#...#", "#.###", "#.#.#", "#.###", "#....", ".###.");
        Set('A', "..#..", ".#.#.", "#...#", "#...#", "#####", "#...#", "#...#");
        Set('B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
        Set('C', ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###.");
        Set('D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
        Set('E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
        Set('F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
        Set('G', ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###.");
        Set('H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Set('I', ".###.", "..#..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Set('J', "..###", "...#.", "...#.", "...#.", "#..#.", "#..#.", ".##..");
        Set('K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
        Set('L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
        Set('M', "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#");
        Set('N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
        Set('O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Set('P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
        Set('Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
        Set('R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
        Set('S', ".###.", "#...#", "#....", ".###.", "....#", "#...#", ".###.");
        Set('T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Set('U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Set('V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
        Set('W', "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#");
        Set('X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
        Set('Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
        Set('Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
        Set('[', ".###.", ".#...", ".#...", ".#...", ".#...", ".#...", ".###.");
        Set('\\', "#....", ".#...", ".#...", "..#..", "...#.", "...#.", "....#");
        Set(']', ".###.", "...#.", "...#.", "...#.", "...#.", "...#.", ".###.");
        Set('^', "..#..", ".#.#.", "#...#", ".....", ".....", ".....", ".....");
        Set('_', ".....", ".....", ".....", ".....", ".....", ".....", "#####");
        Set('`', ".#...", "..#..", "...#.", ".....", ".....", ".....", ".....");
        Set('a', ".....", ".....", ".###.", "....#", ".####", "#...#", ".####");
        Set('b', "#....", "#....", "####.", "#...#", "#...#", "#...#", "####.");
        Set('c', ".....", ".....", ".###.", "#....", "#....", "#....", ".###.");
        Set('d', "....#", "....#", ".####", "#...#", "#...#", "#...#", ".####");
        Set('e', ".....", ".....", ".###.", "#...#", "#####", "#....", ".###.");
        Set('f', "..##.", ".#..#", ".#...", "###..", ".#...", ".#...", ".#...");
        Set('g', ".....", ".....", ".####", "#...#", ".####", "....#", ".###.");
        Set('h', "#....", "#....", "####.", "#...#", "#...#", "#...#", "#...#");
        Set('i', "..#..", ".....", ".##..", "..#..", "..#..", "..#..", ".###.");
        Set('j', "...#.", ".....", "..##.", "...#.", "...#.", "#..#.", ".##..");
        Set('k', "#....", "#....", "#..#.", "#.#..", "##...", "#.#..", "#..#.");
        Set('l', ".##..", "..#..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Set('m', ".....", ".....", "##.#.", "#.#.#", "#.#.#", "#...#", "#...#");
        Set('n', ".....", ".....", "####.", "#...#", "#...#", "#...#", "#...#");
        Set('o', ".....", ".....", ".###.", "#...#", "#...#", "#...#", ".###.");
        Set('p', ".....", ".....", "####.", "#...#", "####.", "#....", "#....");
        Set('q', ".....", ".....", ".####", "#...#", ".####", "....#", "....#");
        Set('r', ".....", ".....", "#.##.", "##...", "#....", "#....", "#....");
        Set('s', ".....", ".....", ".####", "#....", ".###.", "....#", "####.");
        Set('t', ".#...", ".#...", "###..", ".#...", ".#...", ".#..#", "..##.");
        Set('u', ".....", ".....", "#...#", "#...#", "#...#", "#..##", ".##.#");
        Set('v', ".....", ".....", "#...#", "#...#", "#...#", ".#.#.", "..#..");
        Set('w', ".....", ".....", "#...#", "#...#", "#.#.#", "#.#.#", ".#.#.");
        Set('x', ".....", ".....", "#...#", ".#.#.", "..#..", ".#.#.", "#...#");
        Set('y', ".....", ".....", "#...#", "#...#", ".####", "....#", ".###.");
        Set('z', ".....", ".....", "#####", "...#.", "..#..", ".#...", "#####");
        Set('{', "...##", "..#..", "..#..", ".#...", "..#..", "..#..", "...##");
        Set('|', "..#..", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Set('}', "##...", "..#..", "..#..", "...#.", "..#..", "..#..", "##...");
        Set('~', ".....", ".....", ".#...", "#.#.#", "...#.", ".....", ".....");
        return table;
    }
}
