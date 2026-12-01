namespace WpfApp4.Emu.Devices.Printers;

/// <summary>Independent, deliberately partial MPS-803 command interpreter.</summary>
internal static class Mps803Parser
{
    public static RenderResult Render(Stream input, RenderOptions options)
    {
        var result = new RenderResult { Printer = "Mps803" };
        var page = new RasterPage(options);
        long offset = 0;
        bool dirty = false, bitImage = false, quote = false, reverse = false;
        bool business = options.SecondaryAddress == 7, initialBusiness = business;
        bool warnedFont = false, escape = false;
        int repeat = 1, pending = 0;
        var parameters = new List<byte>(2);
        int textSpacing = 2160 / options.Mps803LineSpacing;
        page.SetLineSpacing(textSpacing);

        void Diagnostic(long at, string code, string message, bool error = false)
        {
            result.Diagnostics.Add(new(at, code, message, error));
            if (error && options.Strict) throw new InvalidDataException($"{code} at byte offset {at}: {message}");
        }
        void NewPage()
        {
            if (dirty) result.Pages.Add(page.Bitmap.Copy());
            var next = new RasterPage(options);
            next.CopySettingsFrom(page);
            page.Dispose(); page = next; dirty = false;
        }
        void Feed(float step)
        {
            if (page.Y + step + 210 > page.Height - 216) NewPage();
            else page.LineFeed(step);
        }
        void Text(byte value, long at)
        {
            if (!warnedFont)
            {
                Diagnostic(at, "MPS803_FONT_APPROXIMATION", "MPS-803 glyphs use original synthetic shapes; printer ROM glyphs have not been verified.");
                warnedFont = true;
            }
            if (page.X + page.Cell > 216 + 80 * 216) Feed(textSpacing);
            if (page.Y + 210 > page.Height - 216) NewPage();
            if (!page.Print(value)) Diagnostic(at, "MPS803_GLYPH_MISSING", $"No synthetic glyph for 0x{value:X2}; a replacement box was rendered.", true);
            dirty = true;
        }
        void Graphic(byte value, long at)
        {
            if (!warnedFont)
            {
                Diagnostic(at, "MPS803_FONT_APPROXIMATION", "MPS-803 glyphs use original synthetic shapes; printer ROM glyphs have not been verified.");
                warnedFont = true;
            }
            if (page.X + page.Cell > 216 + 80 * 216) Feed(textSpacing);
            if (!page.PrintPetGraphic(value, reverse))
                Diagnostic(at, "MPS803_GLYPH_MISSING", $"PETSCII graphic 0x{value:X2} has no authored stand-in; a replacement box was rendered.", true);
            dirty = true;
        }
        void Dot(byte data, long at)
        {
            if (page.X + 36 > 216 + 480 * 36) Feed(210);
            if (page.Y + 210 > page.Height - 216) NewPage();
            page.DotColumn(data, false, 36, 30, 7);
            dirty = true;
        }

        if (initialBusiness)
            Diagnostic(0, "MPS803_SA7_APPROXIMATION", "Secondary address 7 selects business character mode; synthetic glyphs are used.");
        try
        {
            int b;
            while ((b = input.ReadByte()) >= 0)
            {
                long at = offset++;
                if (pending != 0)
                {
                    if (pending == 1)
                    {
                        repeat = b == 0 ? 256 : b;
                        pending = 2;
                        continue;
                    }
                    if (pending == 2)
                    {
                        for (int i = 0; i < repeat; i++) Dot((byte)b, at);
                        repeat = 1; pending = 0; continue;
                    }
                    if (pending is 3 or 4)
                    {
                        parameters.Add((byte)b);
                        if (parameters.Count < 2) continue;
                        if (pending == 3)
                        {
                            if (parameters[0] is >= 48 and <= 57 && parameters[1] is >= 48 and <= 57)
                                page.SetCharacterPosition((parameters[0] - 48) * 10 + parameters[1] - 48);
                            else Diagnostic(at, "MPS803_BAD_TAB", "CHR$(16) requires two ASCII decimal digits.", true);
                        }
                        else page.SetDotColumnPosition(parameters[0] * 256 + parameters[1], 36);
                        parameters.Clear(); pending = 0; escape = false; dirty = true; continue;
                    }
                }

                if (escape)
                {
                    escape = false;
                    if (b == 16) { pending = 4; parameters.Clear(); continue; }
                    Diagnostic(at - 1, "MPS803_UNKNOWN_ESCAPE", $"Unknown MPS-803 ESC follower 0x{b:X2}; stopped because command length is unknown.", true);
                    break;
                }
                if (b == 10) { Feed(bitImage ? 210 : textSpacing); dirty = true; continue; }
                if (b == 13)
                {
                    Feed(bitImage ? 210 : textSpacing);
                    bitImage = quote = reverse = false; business = initialBusiness;
                    page.SetReverse(false); page.SetExpanded(false); page.SetLineSpacing(textSpacing);
                    dirty = true; continue;
                }
                if (b == 34) { Text((byte)'"', at); quote = !quote; continue; }
                if (quote && (b < 32 || b is >= 128 and <= 159))
                {
                    page.SetReverse(true); Text((byte)'?', at); page.SetReverse(reverse);
                    Diagnostic(at, "MPS803_QUOTED_CONTROL_APPROX", "Quoted control is represented by a reversed question mark; the ROM control glyph is unavailable.");
                    continue;
                }
                if (bitImage && b >= 128) { Dot((byte)b, at); continue; }
                if (!quote)
                {
                    switch (b)
                    {
                        case 8: bitImage = true; page.SetLineSpacing(210); dirty = true; continue;
                        case 14: bitImage = false; page.SetExpanded(true); page.SetLineSpacing(textSpacing); dirty = true; continue;
                        case 15: bitImage = false; page.SetExpanded(false); page.SetLineSpacing(textSpacing); dirty = true; continue;
                        case 16: pending = 3; parameters.Clear(); dirty = true; continue;
                        case 17: business = true; dirty = true; continue;
                        case 18: reverse = true; page.SetReverse(true); dirty = true; continue;
                        case 26: if (bitImage) { pending = 1; dirty = true; continue; } break;
                        case 27: escape = true; continue;
                        case 145: business = false; dirty = true; continue;
                        case 146: reverse = false; page.SetReverse(false); dirty = true; continue;
                    }
                }
                if (b is >= 32 and <= 64 or >= 91 and <= 96) { Text((byte)b, at); continue; }
                if (b is >= 65 and <= 90) { Text((byte)(business ? 'a' + b - 65 : b), at); continue; }
                if (b is >= 97 and <= 122)
                {
                    if (business) Text((byte)('A' + b - 97), at); else Graphic((byte)b, at);
                    continue;
                }
                if (b is >= 193 and <= 218) { Text((byte)('A' + b - 193), at); continue; }
                if (b >= 127) Graphic((byte)b, at);
            }
            if (pending != 0 || escape)
                Diagnostic(pending == 0 ? Math.Max(0, offset - 1) : Math.Max(0, offset - (pending == 2 ? 2 : parameters.Count + 1)),
                    "MPS803_TRUNCATED", "Input ended inside an MPS-803 command.", true);
            if (dirty) result.Pages.Add(page.Bitmap.Copy());
            return result;
        }
        catch { result.Dispose(); throw; }
        finally { page.Dispose(); }
    }
}
