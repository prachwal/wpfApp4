namespace WpfApp4.Emu.Machines.CoCo;

public sealed record Mc6847VdgSnapshot(byte ModeRegister);

/// <summary>
/// Motorola MC6847 Video Display Generator (256x192 ARGB):
/// - Alphanumeric 32x16 (8x12 cells with internal 5x7 font, normal/inverse, green/orange CSS)
/// - Semigraphics 4 (64x32 blocks, 8 colors) and Semigraphics 6 (64x48 blocks, 4 colors per CSS)
/// - Graphics modes GM0..GM2 (CG1, RG1, CG2, PMODE 0 RG2, PMODE 1 CG3, PMODE 2 RG3, PMODE 3 CG6, PMODE 4 RG6).
/// </summary>
public sealed class Mc6847Vdg
{
    public const int FrameWidth = 256;
    public const int FrameHeight = 192;
    public const int FrameSize = FrameWidth * FrameHeight;
    public const int AlphanumericColumns = 32;
    public const int AlphanumericRows = 16;
    public const int AlphanumericCellCount = AlphanumericColumns * AlphanumericRows;

    // PIA2 Port B ($FF22 bits 7..3) VDG control lines
    public const byte MaskGraphics = 0x80; // ~A/G
    public const byte MaskGm2 = 0x40;
    public const byte MaskGm1 = 0x20;
    public const byte MaskGm0 = 0x10;      // also ~INT/EXT in alphanumeric/semigraphics
    public const byte MaskCss = 0x08;      // Color Set Select

    // Convenience mode bytes for PMODE 0..4 (GM2:GM1:GM0 + ~A/G=1)
    public const byte ModePmode0 = 0xB0;   // RG2: 128x96, 2 colors (1.5 KiB)
    public const byte ModePmode1 = 0xC0;   // CG3: 128x96, 4 colors (3 KiB)
    public const byte ModePmode2 = 0xD0;   // RG3: 128x192, 2 colors (3 KiB)
    public const byte ModePmode3 = 0xE0;   // CG6: 128x192, 4 colors (6 KiB)
    public const byte ModePmode4 = 0xF0;   // RG6: 256x192, 2 colors (6 KiB)

    private const uint ColorBlack = 0xFF000000u;
    private const uint ColorDarkGreen = 0xFF003000u;
    private const uint ColorDarkOrange = 0xFF381800u;
    private const uint ColorGreen = 0xFF07E807u;
    private const uint ColorYellow = 0xFFF5F507u;
    private const uint ColorBlue = 0xFF2020F5u;
    private const uint ColorRed = 0xFFE82020u;
    private const uint ColorBuff = 0xFFF0F0E0u;
    private const uint ColorCyan = 0xFF07E8D8u;
    private const uint ColorMagenta = 0xFFE820E8u;
    private const uint ColorOrange = 0xFFFF8807u;

    private static readonly uint[] Palette =
    [
        ColorGreen,
        ColorYellow,
        ColorBlue,
        ColorRed,
        ColorBuff,
        ColorCyan,
        ColorMagenta,
        ColorOrange,
    ];

    // MC6847 internal 5x7 character generator ROM for codes $00..$3F (bits 4..0 = columns left..right).
    private static readonly byte[] Font5x7 =
    [
        // $00 '@'
        0x0E, 0x11, 0x17, 0x15, 0x17, 0x10, 0x0E,
        // $01 'A'
        0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11,
        // $02 'B'
        0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E,
        // $03 'C'
        0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E,
        // $04 'D'
        0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C,
        // $05 'E'
        0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F,
        // $06 'F'
        0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10,
        // $07 'G'
        0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F,
        // $08 'H'
        0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11,
        // $09 'I'
        0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E,
        // $0A 'J'
        0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C,
        // $0B 'K'
        0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11,
        // $0C 'L'
        0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F,
        // $0D 'M'
        0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11,
        // $0E 'N'
        0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11,
        // $0F 'O'
        0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E,
        // $10 'P'
        0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10,
        // $11 'Q'
        0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D,
        // $12 'R'
        0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11,
        // $13 'S'
        0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E,
        // $14 'T'
        0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04,
        // $15 'U'
        0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E,
        // $16 'V'
        0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04,
        // $17 'W'
        0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11,
        // $18 'X'
        0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11,
        // $19 'Y'
        0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04,
        // $1A 'Z'
        0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F,
        // $1B '['
        0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E,
        // $1C '\'
        0x00, 0x10, 0x08, 0x04, 0x02, 0x01, 0x00,
        // $1D ']'
        0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E,
        // $1E '^' (up arrow)
        0x04, 0x0E, 0x15, 0x04, 0x04, 0x04, 0x04,
        // $1F '_' (left arrow)
        0x00, 0x04, 0x08, 0x1F, 0x08, 0x04, 0x00,
        // $20 ' '
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        // $21 '!'
        0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04,
        // $22 '"'
        0x0A, 0x0A, 0x0A, 0x00, 0x00, 0x00, 0x00,
        // $23 '#'
        0x0A, 0x0A, 0x1F, 0x0A, 0x1F, 0x0A, 0x0A,
        // $24 '$'
        0x04, 0x0F, 0x14, 0x0E, 0x05, 0x1E, 0x04,
        // $25 '%'
        0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03,
        // $26 '&'
        0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D,
        // $27 '\''
        0x04, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00,
        // $28 '('
        0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02,
        // $29 ')'
        0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08,
        // $2A '*'
        0x00, 0x04, 0x15, 0x0E, 0x15, 0x04, 0x00,
        // $2B '+'
        0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00,
        // $2C ','
        0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x08,
        // $2D '-'
        0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00,
        // $2E '.'
        0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C,
        // $2F '/'
        0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x00,
        // $30 '0'
        0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E,
        // $31 '1'
        0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E,
        // $32 '2'
        0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F,
        // $33 '3'
        0x1F, 0x02, 0x04, 0x06, 0x01, 0x11, 0x0E,
        // $34 '4'
        0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02,
        // $35 '5'
        0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E,
        // $36 '6'
        0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E,
        // $37 '7'
        0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08,
        // $38 '8'
        0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E,
        // $39 '9'
        0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C,
        // $3A ':'
        0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00,
        // $3B ';'
        0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x04, 0x08,
        // $3C '<'
        0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02,
        // $3D '='
        0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00,
        // $3E '>'
        0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08,
        // $3F '?'
        0x0E, 0x11, 0x01, 0x02, 0x04, 0x00, 0x04,
    ];

    private readonly uint[] _frame = new uint[FrameSize];
    private byte _modeRegister;

    public byte ModeRegister => _modeRegister;
    public bool IsGraphicsMode => (_modeRegister & MaskGraphics) != 0;
    public bool IsColorSet1 => (_modeRegister & MaskCss) != 0;
    public int GraphicsMode => (_modeRegister >> 4) & 0x07;

    public void Reset()
    {
        _modeRegister = 0;
        Array.Fill(_frame, ColorGreen);
    }

    public void SetMode(byte pia2PortBOutput) => _modeRegister = (byte)(pia2PortBOutput & 0xF8);

    public void CopyFrame(Span<uint> destination)
    {
        if (destination.Length != FrameSize)
        {
            throw new ArgumentException($"MC6847 frame buffer must be {FrameWidth}x{FrameHeight} pixels.", nameof(destination));
        }

        _frame.CopyTo(destination);
    }

    public void RenderFullFrame(ReadOnlySpan<byte> ram, int displayBase, int ramMask)
    {
        for (int line = 0; line < FrameHeight; line++)
        {
            RenderScanline(line, ram, displayBase, ramMask);
        }
    }

    public void RenderScanline(int line, ReadOnlySpan<byte> ram, int displayBase, int ramMask)
    {
        if ((uint)line >= FrameHeight)
        {
            return;
        }

        Span<uint> row = _frame.AsSpan(line * FrameWidth, FrameWidth);
        bool css = (_modeRegister & MaskCss) != 0;

        if ((_modeRegister & MaskGraphics) == 0)
        {
            RenderAlphanumericOrSemigraphicsScanline(line, row, ram, displayBase, ramMask, css);
            return;
        }

        int gm = (_modeRegister >> 4) & 0x07;
        switch (gm)
        {
            case 0: // CG1: 64x64, 4 colors (16 bytes/row)
                RenderFourColorGraphicsScanline(row, ram, displayBase + (line / 3) * 16, ramMask, css, 16, 4);
                break;
            case 1: // RG1: 128x64, 2 colors (16 bytes/row)
                RenderTwoColorGraphicsScanline(row, ram, displayBase + (line / 3) * 16, ramMask, css, 16, 2);
                break;
            case 2: // CG2: 128x64, 4 colors (32 bytes/row)
                RenderFourColorGraphicsScanline(row, ram, displayBase + (line / 3) * 32, ramMask, css, 32, 2);
                break;
            case 3: // RG2 / PMODE 0: 128x96, 2 colors (16 bytes/row)
                RenderTwoColorGraphicsScanline(row, ram, displayBase + (line >> 1) * 16, ramMask, css, 16, 2);
                break;
            case 4: // CG3 / PMODE 1: 128x96, 4 colors (32 bytes/row)
                RenderFourColorGraphicsScanline(row, ram, displayBase + (line >> 1) * 32, ramMask, css, 32, 2);
                break;
            case 5: // RG3 / PMODE 2: 128x192, 2 colors (16 bytes/row)
                RenderTwoColorGraphicsScanline(row, ram, displayBase + line * 16, ramMask, css, 16, 2);
                break;
            case 6: // CG6 / PMODE 3: 128x192, 4 colors (32 bytes/row)
                RenderFourColorGraphicsScanline(row, ram, displayBase + line * 32, ramMask, css, 32, 2);
                break;
            default: // RG6 / PMODE 4: 256x192, 2 colors (32 bytes/row)
                RenderTwoColorGraphicsScanline(row, ram, displayBase + line * 32, ramMask, css, 32, 1);
                break;
        }
    }

    public static byte ToAscii(byte screenCode)
    {
        if ((screenCode & 0x80) != 0)
        {
            return (byte)' ';
        }

        int code = screenCode & 0x3F;
        return code switch
        {
            0x00 => (byte)'@',
            <= 0x1A => (byte)('A' + code - 1),
            0x1B => (byte)'[',
            0x1C => (byte)'\\',
            0x1D => (byte)']',
            0x1E => (byte)'^',
            0x1F => (byte)'_',
            _ => (byte)code,
        };
    }

    public Mc6847VdgSnapshot CaptureState() => new(_modeRegister);

    public void RestoreState(Mc6847VdgSnapshot snapshot, ReadOnlySpan<byte> ram, int displayBase, int ramMask)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _modeRegister = (byte)(snapshot.ModeRegister & 0xF8);
        RenderFullFrame(ram, displayBase, ramMask);
    }

    private void RenderAlphanumericOrSemigraphicsScanline(
        int line,
        Span<uint> row,
        ReadOnlySpan<byte> ram,
        int displayBase,
        int ramMask,
        bool css)
    {
        int charRow = line / 12;
        int yInCell = line % 12;
        int rowAddr = displayBase + (charRow << 5);
        bool sg6 = (_modeRegister & MaskGm0) != 0;

        uint normalBg = css ? ColorOrange : ColorGreen;
        uint normalFg = css ? ColorDarkOrange : ColorDarkGreen;

        for (int col = 0; col < AlphanumericColumns; col++)
        {
            byte cell = ram[(rowAddr + col) & ramMask];
            int xBase = col << 3;

            if ((cell & 0x80) == 0)
            {
                bool normal = (cell & 0x40) != 0;
                uint bg = normal ? normalBg : normalFg;
                uint fg = normal ? normalFg : normalBg;

                if (yInCell is >= 2 and <= 8)
                {
                    byte glyphRow = Font5x7[(cell & 0x3F) * 7 + (yInCell - 2)];
                    row[xBase] = bg;
                    row[xBase + 1] = (glyphRow & 0x10) != 0 ? fg : bg;
                    row[xBase + 2] = (glyphRow & 0x08) != 0 ? fg : bg;
                    row[xBase + 3] = (glyphRow & 0x04) != 0 ? fg : bg;
                    row[xBase + 4] = (glyphRow & 0x02) != 0 ? fg : bg;
                    row[xBase + 5] = (glyphRow & 0x01) != 0 ? fg : bg;
                    row[xBase + 6] = bg;
                    row[xBase + 7] = bg;
                }
                else
                {
                    row.Slice(xBase, 8).Fill(bg);
                }

                continue;
            }

            if (!sg6)
            {
                // Semigraphics 4: 2x2 blocks per cell (4x6 px each), 8 colors from bits 6..4
                uint color = Palette[(cell >> 4) & 0x07];
                int shift = yInCell < 6 ? 2 : 0;
                uint leftColor = ((cell >> (shift + 1)) & 1) != 0 ? color : ColorBlack;
                uint rightColor = ((cell >> shift) & 1) != 0 ? color : ColorBlack;
                row.Slice(xBase, 4).Fill(leftColor);
                row.Slice(xBase + 4, 4).Fill(rightColor);
            }
            else
            {
                // Semigraphics 6: 2x3 blocks per cell (4x4 px each), color from CSS + D7/D6
                int colorIndex = (css ? 4 : 0) | 2 | ((cell >> 6) & 1);
                uint color = Palette[colorIndex];
                int blockRow = yInCell >> 2;
                int shift = (2 - blockRow) * 2;
                uint leftColor = ((cell >> (shift + 1)) & 1) != 0 ? color : ColorBlack;
                uint rightColor = ((cell >> shift) & 1) != 0 ? color : ColorBlack;
                row.Slice(xBase, 4).Fill(leftColor);
                row.Slice(xBase + 4, 4).Fill(rightColor);
            }
        }
    }

    private static void RenderTwoColorGraphicsScanline(
        Span<uint> row,
        ReadOnlySpan<byte> ram,
        int rowAddr,
        int ramMask,
        bool css,
        int bytesPerRow,
        int pixelWidth)
    {
        uint fg = css ? ColorBuff : ColorGreen;
        int x = 0;

        for (int b = 0; b < bytesPerRow; b++)
        {
            byte value = ram[(rowAddr + b) & ramMask];
            for (int bit = 7; bit >= 0; bit--)
            {
                uint color = ((value >> bit) & 1) != 0 ? fg : ColorBlack;
                if (pixelWidth == 1)
                {
                    row[x++] = color;
                }
                else
                {
                    row.Slice(x, pixelWidth).Fill(color);
                    x += pixelWidth;
                }
            }
        }
    }

    private static void RenderFourColorGraphicsScanline(
        Span<uint> row,
        ReadOnlySpan<byte> ram,
        int rowAddr,
        int ramMask,
        bool css,
        int bytesPerRow,
        int pixelWidth)
    {
        int paletteBase = css ? 4 : 0;
        int x = 0;

        for (int b = 0; b < bytesPerRow; b++)
        {
            byte value = ram[(rowAddr + b) & ramMask];
            for (int shift = 6; shift >= 0; shift -= 2)
            {
                uint color = Palette[paletteBase + ((value >> shift) & 0x03)];
                row.Slice(x, pixelWidth).Fill(color);
                x += pixelWidth;
            }
        }
    }
}
