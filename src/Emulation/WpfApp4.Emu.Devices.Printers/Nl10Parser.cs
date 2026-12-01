namespace WpfApp4.Emu.Devices.Printers;

/// <summary>
/// Limited NL-10/Commodore-cartridge interpreter. Command semantics are derived
/// from the pinned VICE driver; no cartridge programming manual was available.
/// </summary>
internal static class Nl10Parser
{
    private enum GraphicsMode { Off, SevenPinSingle, SevenPinDouble }

    public static RenderResult Render(Stream input, RenderOptions options)
    {
        var result = new RenderResult { Printer = "StarNl10" };
        var page = new RasterPage(options);
        long offset = 0;
        bool dirty = false, reverse = false, quote = false;
        bool ascii = options.Nl10Mode == Nl10CharacterMode.Ascii;
        bool cbmText = options.SecondaryAddress == 7;
        bool expanded = false, elite = false, compressed = false;
        int lineSpacing = 360, topMargin = 0;
        var graphics = GraphicsMode.Off;
        var tabs = Enumerable.Range(1, 9).Select(n => n * 8).ToArray();
        page.SetLineSpacing(lineSpacing);

        void Diagnostic(long at, string code, string message, bool error = false)
        {
            result.Diagnostics.Add(new(at, code, message, error));
            if (error && options.Strict) throw new InvalidDataException($"{code} at byte offset {at}: {message}");
        }
        void NewPage()
        {
            if (dirty) result.Pages.Add(page.Bitmap.Copy());
            var next = new RasterPage(options); next.CopySettingsFrom(page);
            page.Dispose(); page = next; dirty = false;
        }
        void Feed(float amount)
        {
            if (page.Y + amount + 270 > page.Height - 216) NewPage();
            else page.LineFeed(amount);
        }
        void Character(byte value, long at)
        {
            float pitch = compressed ? 126 : elite ? 180 : 216;
            if (expanded) pitch *= 2;
            page.SetExpanded(false);
            page.SetPitch(pitch);
            if (page.X + pitch > 216 + 80 * 216) Feed(lineSpacing);
            if (page.Y + 270 > page.Height - 216) NewPage();
            bool mapped;
            if (ascii)
            {
                byte printable = value >= 128 ? (byte)(value - 128) : value;
                mapped = page.Print(printable);
            }
            else if (cbmText)
            {
                byte printable = value is >= 193 and <= 218 ? (byte)('A' + value - 193) : value;
                mapped = page.Print(printable);
            }
            else if (value is >= 32 and <= 90)
            {
                mapped = page.Print(value);
            }
            else
            {
                mapped = page.PrintPetGraphic(value, reverse);
            }
            dirty = true;
            if (!mapped)
                Diagnostic(at, "NL10_GLYPH_APPROXIMATION", $"Character 0x{value:X2} is rendered with an authored approximation or replacement box; NL-10 cartridge glyphs are unavailable.");
        }
        void DrawSevenPin(byte data, long at)
        {
            float pitch = graphics == GraphicsMode.SevenPinDouble ? 18 : 36;
            if (page.X + pitch > 216 + 80 * 216) Feed(lineSpacing);
            if (page.Y + 210 > page.Height - 216) NewPage();
            page.DotColumn(data, false, pitch, 30, 7);
            dirty = true;
        }
        int ReadCommandByte(long start)
        {
            int b = input.ReadByte();
            if (b >= 0) offset++;
            else Diagnostic(start, "NL10_TRUNCATED", "Input ended inside an NL-10 command.", true);
            return b;
        }
        bool ReadExact(int count, long start, out byte[] data)
        {
            data = new byte[count];
            for (int i = 0; i < count; i++)
            {
                int b = ReadCommandByte(start);
                if (b < 0) return false;
                data[i] = (byte)b;
            }
            return true;
        }
        bool GraphicsPayload(int pitch, int count, long start)
        {
            if (count > 16384)
            {
                Diagnostic(start, "NL10_GRAPHICS_LENGTH", $"Graphics payload length {count} exceeds the safe 16384-byte limit.", true);
                throw new InvalidDataException($"NL-10 graphics payload too large at byte offset {start}.");
            }
            graphics = GraphicsMode.Off;
            for (int col = 0; col < count; col++)
            {
                int b = ReadCommandByte(start);
                if (b < 0) return false;
                if (page.X + pitch > 216 + 80 * 216) Feed(lineSpacing);
                if (page.Y + 240 > page.Height - 216) NewPage();
                page.DotColumn((byte)b, true, pitch, 30, 8);
                dirty = true;
            }
            return true;
        }
        void Escape(long start)
        {
            int command = ReadCommandByte(start);
            if (command < 0) return;
            int n;
            switch (command)
            {
                case '@':
                    graphics = GraphicsMode.Off; reverse = quote = expanded = elite = compressed = false;
                    lineSpacing = 360; page.Reset(); page.SetLineSpacing(lineSpacing); dirty = true; return;
                case 'K': case 'L': case 'Y': case 'Z':
                    if (!ReadExact(2, start, out var lengthBytes)) return;
                    int count = lengthBytes[0] + lengthBytes[1] * 256;
                    int pitch = command == 'K' ? 36 : command is 'L' or 'Y' ? 18 : 9;
                    GraphicsPayload(pitch, count, start); return;
                case 'M': elite = true; compressed = false; page.SetPitch(180); return;
                case 'P': elite = compressed = false; page.SetPitch(216); return;
                case 'D':
                    var list = new List<int>(); bool terminated = false;
                    for (int i = 0; i <= 40; i++)
                    {
                        n = ReadCommandByte(start); if (n < 0) return;
                        if (n == 0) { terminated = true; break; }
                        if (n > (list.Count == 0 ? 0 : list[^1])) list.Add(n);
                        else { Diagnostic(start, "NL10_TAB_PARAMETER", "Horizontal tabs must increase; invalid tab ignored.", true); }
                    }
                    if (!terminated) { Diagnostic(start, "NL10_TAB_TRUNCATED", "ESC D did not end within the 40-tab limit.", true); throw new InvalidDataException($"NL-10 tab sequence has no terminator at byte offset {start}."); }
                    tabs = list.ToArray();
                    return;
                case ']':
                    n = ReadCommandByte(start); if (n < 0) return;
                    if (n is 0 or '0') ascii = false;
                    else if (n is 1 or '1') ascii = true;
                    else Diagnostic(start, "NL10_PARAMETER", "ESC ] expects 0 or 1.", true);
                    if (!ascii) cbmText = options.SecondaryAddress == 7;
                    return;
                case 'h':
                    n = ReadCommandByte(start); if (n < 0) return;
                    if (n == 0) expanded = false;
                    else if (n <= 6) Diagnostic(start, "NL10_SIZE_UNAVAILABLE", "ESC h size is not rendered; parameter consumed.");
                    else Diagnostic(start, "NL10_PARAMETER", "ESC h accepts size 0..6.", true);
                    return;
                case 'x':
                    n = ReadCommandByte(start); if (n < 0) return;
                    if (n is 1 or '1') Diagnostic(start, "NL10_NLQ_UNAVAILABLE", "NLQ mode was selected, but the NL-10 NLQ font is not implemented.");
                    else if (n is not (0 or '0')) Diagnostic(start, "NL10_PARAMETER", "ESC x expects 0 or 1.", true);
                    return;
                case '~':
                    n = ReadCommandByte(start); if (n < 0) return;
                    Diagnostic(start, "NL10_SLASHED_ZERO_UNAVAILABLE", "ESC ~ was consumed; crossed-zero glyph rendering is not implemented."); return;
                case 'r':
                    n = ReadCommandByte(start); if (n < 0) return;
                    topMargin = n; Diagnostic(start, "NL10_TOP_MARGIN_PARTIAL", $"Top-margin parameter {topMargin} was consumed; exact page-margin timing is not emulated."); return;
                case 'a':
                    n = ReadCommandByte(start); if (n < 0) return;
                    Diagnostic(start, "NL10_ALIGNMENT_UNAVAILABLE", "ESC a alignment is not implemented in the VICE reference and is consumed without changing alignment."); return;
                default:
                    Diagnostic(start, "NL10_UNKNOWN_ESCAPE", $"Unknown ESC 0x{command:X2}; stopped because payload length is unknown.", true);
                    throw new InvalidDataException($"Unknown NL-10 escape at byte offset {start}; synchronization is unknown.");
            }
        }

        if (options.Nl10Mode == Nl10CharacterMode.Ascii)
            Diagnostic(0, "NL10_MODE_UNVERIFIED", "ASCII cartridge mode is selected externally; cartridge-specific behavior is based on VICE, not a verified cartridge manual.");
        else Diagnostic(0, "NL10_MODE_UNVERIFIED", "Commodore cartridge mode is selected externally; command behavior is VICE-derived and not verified against the missing cartridge manual.");
        try
        {
            int b;
            while ((b = input.ReadByte()) >= 0)
            {
                long at = offset++;
                if (graphics != GraphicsMode.Off && (b & 0x80) != 0) { DrawSevenPin((byte)b, at); continue; }
                if (b == 27) { Escape(at); continue; }
                if (ascii)
                {
                    switch (b)
                    {
                        case 8: page.Backspace(); dirty = true; continue;
                        case 9:
                            int currentColumn = Math.Max(0, (int)((page.X - 216) / Math.Max(1, page.Cell)));
                            int next = tabs.FirstOrDefault(t => t > currentColumn);
                            if (next > 0) page.SetCharacterPosition(next);
                            dirty = true; continue;
                        case 14: expanded = true; page.SetExpanded(true); dirty = true; continue;
                        case 15: compressed = true; page.SetPitch(126); dirty = true; continue;
                        case 18: elite = false; page.SetPitch(216); dirty = true; continue;
                        case 10: Feed(lineSpacing); dirty = true; continue;
                        case 12: NewPage(); continue;
                        case 13: Feed(lineSpacing); page.SetExpanded(false); expanded = false; dirty = true; continue;
                        case 0: case 7: break;
                        default: if (b >= 32) Character((byte)b, at); continue;
                    }
                    continue;
                }

                switch (b)
                {
                    case 8: graphics = GraphicsMode.SevenPinSingle; lineSpacing = 210; page.SetLineSpacing(lineSpacing); dirty = true; continue;
                    case 9: graphics = GraphicsMode.SevenPinDouble; lineSpacing = 210; page.SetLineSpacing(lineSpacing); dirty = true; continue;
                    case 10: Feed(lineSpacing); dirty = true; continue;
                    case 12: NewPage(); continue;
                    case 13: Feed(lineSpacing); lineSpacing = 360; page.SetLineSpacing(lineSpacing); reverse = quote = false; page.SetReverse(false); page.SetExpanded(false); expanded = false; cbmText = options.SecondaryAddress == 7; dirty = true; continue;
                    case 14: expanded = true; page.SetExpanded(true); graphics = GraphicsMode.Off; lineSpacing = 360; page.SetLineSpacing(lineSpacing); dirty = true; continue;
                    case 15: expanded = false; page.SetExpanded(false); graphics = GraphicsMode.Off; lineSpacing = 360; page.SetLineSpacing(lineSpacing); dirty = true; continue;
                    case 16:
                        if (!ReadExact(2, at, out var pos)) break;
                        if (pos[0] is < 48 or > 57 || pos[1] is < 48 or > 57) Diagnostic(at, "NL10_POSITION_PARAMETER", "CHR$(16) requires two ASCII decimal digits.", true);
                        int col = (pos[0] is >= 48 and <= 57 ? (pos[0] - 48) * 10 : 0) + (pos[1] is >= 48 and <= 57 ? pos[1] - 48 : 0);
                        page.SetCharacterPosition(Math.Min(79, col)); dirty = true; continue;
                    case 17: cbmText = true; dirty = true; continue;
                    case 18: reverse = true; page.SetReverse(true); dirty = true; continue;
                    case 20:
                        if (!ReadExact(2, at, out var rep)) break;
                        if ((rep[1] & 128) != 0) for (int i = 0; i < rep[0]; i++) DrawSevenPin(rep[1], at);
                        else Diagnostic(at, "NL10_REPEAT_GRAPHICS_UNSUPPORTED", "Repeat payload did not contain a 7-pin graphic byte; parameters were consumed.", true);
                        continue;
                    case 34: quote = !quote; Character((byte)'"', at); continue;
                    case 145: cbmText = false; dirty = true; continue;
                    case 146: reverse = false; page.SetReverse(false); dirty = true; continue;
                    case 147: NewPage(); continue;
                    case 0: case 7: break;
                }
                if (quote && b is > 0 and < 32) { Character((byte)'?', at); continue; }
                if (b >= 32) Character((byte)b, at);
            }
            if (dirty) result.Pages.Add(page.Bitmap.Copy());
            return result;
        }
        catch { result.Dispose(); throw; }
        finally { page.Dispose(); }
    }
}
