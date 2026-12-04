using System.IO;
using System.Text;

namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>
/// Spleen 8x16 rearranged into IBM CP437 code-point order (for PC text modes when no VGA font file is available).
/// Built once through the Unicode table of the PSF2 resource: code -> CP437 character -> Spleen glyph.
/// Spleen has no double-line box glyphs; its own table maps them to the single-line ones, so ═║╔ draw as ─│┌.
/// Characters Spleen lacks stay blank. <see cref="BuiltInRetroFont"/> is untouched (C64/ASCII machines).
/// </summary>
public static class Cp437RetroFont
{
    private const string ResourceName = "WpfApp4.Fonts.spleen-8x16.psfu";
    private const int GlyphBytes = 16;

    // CP437 glyphs for the control range 0x00-0x1F (as the PC video BIOS draws them) and 0x7F.
    private const string LowSymbols = "\0☺☻♥♦♣♠•◘○◙♂♀♪♫☼►◄↕‼¶§▬↨↑↓→←∟↔▲▼";

    private static readonly Lazy<RasterGlyphFont> Font = new(Build);

    public static RasterGlyphFont Instance => Font.Value;

    private static RasterGlyphFont Build()
    {
        using Stream stream = typeof(Cp437RetroFont).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded font '{ResourceName}' is missing.");
        using MemoryStream ms = new();
        stream.CopyTo(ms);
        byte[] data = ms.ToArray();

        // PSF1: magic 36 04, mode (bit 0 = 512 glyphs, bit 1 = Unicode table), height; table = UCS-2 LE lists ended by 0xFFFF.
        int count = (data[2] & 1) != 0 ? 512 : 256;
        int tablePos = 4 + (count * GlyphBytes);
        Dictionary<int, int> glyphOf = [];
        for (int g = 0; g < count; g++)
        {
            while (true)
            {
                int v = data[tablePos] | (data[tablePos + 1] << 8);
                tablePos += 2;
                if (v == 0xFFFF)
                {
                    break;
                }

                glyphOf.TryAdd(v, g);
            }
        }

        Encoding cp437 = CodePagesEncodingProvider.Instance.GetEncoding(437)!;
        byte[] atlas = new byte[256 * GlyphBytes];
        byte[] one = new byte[1];
        for (int code = 0; code < 256; code++)
        {
            char ch;
            if (code < 32)
            {
                ch = LowSymbols[code];
            }
            else if (code == 0x7F)
            {
                ch = '⌂';
            }
            else
            {
                one[0] = (byte)code;
                ch = cp437.GetString(one)[0];
            }

            int cp = ch switch { '►' => 0x25B6, '◄' => 0x25C0, _ => ch };
            if (cp != 0 && glyphOf.TryGetValue(cp, out int glyph))
            {
                Array.Copy(data, 4 + (glyph * GlyphBytes), atlas, code * GlyphBytes, GlyphBytes);
            }
        }

        return new RasterGlyphFont(
            "spleen-8x16-cp437", "Spleen 8×16 (CP437)", "PC Screen Font (PSF1), remapped to CP437", "spleen-8x16.psfu",
            glyphWidth: 8, glyphHeight: GlyphBytes, glyphCount: 256, atlas);
    }
}
