
namespace WpfApp4.Emu.Devices.Printers;

// Coordinates are integral 1/2160 inch units; the raster DPI does not affect layout.
internal static class Fx80Parser
{
    public static RenderResult Render(Stream source, RenderOptions options)
    {
        using var engine = new Engine(source, options);
        return engine.Run();
    }

    private sealed record Face(bool Elite, bool Compressed, bool Expanded, bool Emphasis,
        bool DoubleStrike, bool Italic, bool Underline, int Script, bool Proportional);
    private sealed record Mark(int X, int Y, int Advance, Face Face, char Character, byte[]? Ram);

    private sealed class Engine : IDisposable
    {
        private readonly Stream input;
        private readonly RenderOptions options;
        private readonly RenderResult result;
        private int Columns => options.Printer == PrinterKind.Fx100 ? 136 : 80;
        private PageBitmap bitmap = null!;
        private readonly List<Mark> buffer = [];
        private readonly Dictionary<int, byte[]> ram = [];
        private readonly Dictionary<int, int[]> vtabs = [];
        private readonly Dictionary<int, int> densities = [];
        private readonly HashSet<string> warned = [];
        private long offset;
        private int x, y, left, right, spacing, formLength, topOfForm, skip, channel;
        private int[] tabs = [];
        private bool dirty, selected = true, immediate, ramSelected, italicControls, printableControls, failed;
        private bool elite, compressed, expanded, oneLineExpanded, emphasis, doubleStrike, italic, underline, proportional;
        private int script = -1, country, highBit = -1;
        private readonly int width, height;
        private const int Origin = 216;
        private int Pitch => elite ? 180 : compressed && !emphasis && !proportional ? 126 : 216;
        private int Advance => Pitch * ((expanded || oneLineExpanded) ? 2 : 1);
        private Face Current => new(elite, compressed, expanded || oneLineExpanded, emphasis, doubleStrike, italic, underline, script, proportional);

        public Engine(Stream input, RenderOptions options)
        {
            this.input = input; this.options = options;
            result = new RenderResult { Printer = options.Printer == PrinterKind.Fx100 ? "Fx100" : "Fx80" };
            var (w, h) = options.DimensionsMm;
            width = (int)Math.Round(w * 2160 / 25.4); height = (int)Math.Round(h * 2160 / 25.4);
            NewPage(); Reset(false);
        }

        private void NewPage()
        {
            bitmap = new PageBitmap((int)Math.Ceiling(options.DimensionsMm.Width * options.Dpi / 25.4),
                (int)Math.Ceiling(options.DimensionsMm.Height * options.Dpi / 25.4));
            dirty = false;
        }

        private void SavePage()
        {
            if (dirty) result.Pages.Add(bitmap.Copy());
            NewPage();
        }

        private void Reset(bool discard)
        {
            if (discard) buffer.Clear();
            elite = compressed = expanded = oneLineExpanded = emphasis = doubleStrike = italic = underline = proportional = false;
            script = -1; country = 0; highBit = -1; selected = true; immediate = false; ramSelected = italicControls = printableControls = false;
            left = Origin; right = Origin + Columns * 216; x = left;
            spacing = 360; formLength = 11 * 2160; topOfForm = y; skip = channel = 0;
            tabs = Enumerable.Range(1, (Columns - 1) / 8).Select(i => Origin + i * 8 * 216).ToArray();
            vtabs.Clear(); vtabs[0] = Enumerable.Range(1, 32).Select(i => i * 2 * spacing).ToArray();
            densities.Clear(); densities['K'] = 0; densities['L'] = 1; densities['Y'] = 2; densities['Z'] = 3;
        }

        private void Diagnostic(string code, string message, long at, bool error = false)
        {
            result.Diagnostics.Add(new(at, code, message, error));
            if (error && options.Strict) throw new InvalidDataException($"{code} at byte offset {at}: {message}");
        }
        private void Once(string code, string message, long at)
        { if (warned.Add(code)) Diagnostic(code, message, at); }
        private int Read(long start)
        {
            int b = input.ReadByte();
            if (b >= 0) { offset++; return b; }
            if (!failed) Diagnostic("FX_TRUNCATED", "Incomplete command or graphics payload.", start, true);
            failed = true; return -1;
        }
        private int Param(long start) => Read(start);
        private bool Toggle(int n, long start)
        {
            if (n is 0 or 48) return false;
            if (n is 1 or 49) return true;
            Diagnostic("FX_PARAMETER", $"Expected binary/ASCII 0 or 1, received {n}.", start, true);
            return false;
        }
        private void EnsureRoom(int advance)
        {
            if (x + advance > right && x > left) { Flush(); x = left; Feed(spacing); oneLineExpanded = false; }
            if (y + 270 > height && dirty) { Flush(); SavePage(); y = Origin; topOfForm = y; }
        }
        private void Queue(int b, long at)
        {
            Once("FX_FONT_APPROXIMATION", "Built-in glyphs are original approximations, not verified FX-series ROM bitmaps; see COMPATIBILITY.md.", at);
            bool highItalic = b >= 128;
            if (b >= 160) b -= 128;
            if (b >= 128 && b <= 159) b -= 128;
            var c = International((char)b);
            ram.TryGetValue(b, out var glyph);
            if ((!ramSelected || glyph is null) && !Glyphs.TryGet(c, out _))
                Diagnostic("FX_GLYPH_MISSING", $"No built-in glyph for U+{(int)c:X4}; rendering a replacement box.", at, true);
            int advance = Advance;
            if (proportional)
            {
                var rows = Glyphs.Get(c);
                var positions = rows.SelectMany(row => row.Select((bit, index) => (bit, index)))
                    .Where(p => p.bit == '1').Select(p => p.index).ToArray();
                advance = ((positions.Length == 0 ? 3 : positions.Max() - positions.Min() + 2) * 36) * ((expanded || oneLineExpanded) ? 2 : 1);
            }
            EnsureRoom(advance);
            var face = Current;
            if (highItalic) face = face with { Italic = true };
            buffer.Add(new(x, y, advance, face, c, ramSelected ? glyph : null)); x += advance;
            if (ramSelected && glyph is null)
                Diagnostic("FX_RAM_UNDEFINED", $"RAM character {b} is undefined; rendering ROM approximation.", at, true);
            if (immediate || buffer.Count >= 2048) Flush();
        }
        private char International(char c)
        {
            const string positions = "#$@[\\]^`{|}~";
            string[] maps = ["#$@[\\]^`{|}~", "#$à°ç§^`éùè¨", "#$§ÄÖÜ^`äöüß", "£$@[\\]^`{|}~",
                "#$@ÆØÅ^`æøå~", "#¤ÉÄÖÅÜéäöåü", "#$@°\\é^ùàòèì", "₧$@¡Ñ¿^`¨ñ}~", "#$@[¥]^`{|}~"];
            var index = positions.IndexOf(c);
            return index >= 0 && country < maps.Length && index < maps[country].Length ? maps[country][index] : c;
        }
        private void Flush()
        {
            foreach (var mark in buffer) Draw(mark);
            buffer.Clear();
        }
        private void Dot(float px, float py, float diameter = 18)
        {
            if (px >= 0 && py >= 0 && px < width && py < height)
            { bitmap.FillRect(px, py, diameter, diameter, options.Dpi / 2160.0); dirty = true; }
        }
        private void Draw(Mark mark)
        {
            var face = mark.Face;
            float scaleX = (face.Elite ? 180f : face.Compressed && !face.Emphasis && !face.Proportional ? 126f : 216f) / 216 * (face.Expanded ? 2 : 1);
            float scaleY = face.Script >= 0 ? .5f : 1f;
            float baseY = mark.Y + (face.Script == 1 ? 120 : 0);
            void Point(int col, int row, int columns)
            {
                var px = mark.X + col * (columns == 11 ? 18 : 36) * scaleX + (face.Italic ? (7 - row) * 6 : 0);
                var py = baseY + row * 30 * scaleY;
                Dot(px, py);
                if (face.Emphasis) Dot(px + 9, py);
                if (face.DoubleStrike || face.Script >= 0) Dot(px, py + 10);
            }
            if (mark.Ram is { Length: 12 } ramGlyph)
            {
                var lower = (ramGlyph[0] & 128) == 0;
                for (int col = 0; col < 11; col++)
                    for (int row = 0; row < 8; row++)
                        if ((ramGlyph[col + 1] & (128 >> row)) != 0) Point(col, row + (lower ? 1 : 0), 11);
            }
            else
            {
                var rows = Glyphs.Get(mark.Character);
                for (int row = 0; row < rows.Length; row++)
                    for (int col = 0; col < rows[row].Length; col++)
                        if (rows[row][col] == '1') Point(col, row, 5);
            }
            if (face.Underline)
                for (int dx = 0; dx < mark.Advance; dx += 18) Dot(mark.X + dx, mark.Y + 240);
        }
        private void Cancel()
        {
            if (buffer.Count > 0) x = buffer[0].X;
            buffer.Clear();
        }
        private void Delete()
        { if (buffer.Count > 0) { x = buffer[^1].X; buffer.RemoveAt(buffer.Count - 1); } }
        private void Feed(int units)
        {
            Flush(); y = Math.Max(0, y + units);
            if (units > 0 && y >= topOfForm + formLength - skip) FormFeed();
            else if (y + 270 > height && dirty) { SavePage(); y = Origin; topOfForm = y; }
            oneLineExpanded = false;
        }
        private void FormFeed()
        {
            Flush(); SavePage(); y = Origin; topOfForm = y; x = left; oneLineExpanded = false;
        }
        private void SetForm(int units, long at)
        {
            if (units <= 0) { Diagnostic("FX_PARAMETER", "Form length must be positive.", at, true); return; }
            formLength = units; topOfForm = y; skip = 0;
        }
        private int[] ReadTabs(long start, int max, int unit, int origin)
        {
            var values = new List<int>(); int previous = 0;
            while (!failed)
            {
                var n = Read(start);
                if (n <= 0 || n <= previous) break;
                previous = n;
                if (values.Count < max) values.Add(origin + n * unit);
                else Diagnostic("FX_TAB_LIMIT", $"More than {max} tab stops.", start, true);
            }
            return values.ToArray();
        }
        private void Graphics(int mode, int count, bool ninePin, long start)
        {
            Flush();
            int[] pitches = [36, 18, 18, 9, 27, 30, 24];
            if (mode < 0 || mode >= (ninePin ? 2 : pitches.Length))
            {
                Diagnostic("FX_GRAPHICS_MODE", $"Unsupported graphics density {mode}; consuming declared payload.", start, true);
                for (int i = 0; i < count * (ninePin ? 2 : 1) && !failed; i++) Read(start);
                return;
            }
            int pitch = pitches[mode], last = 0;
            for (int col = 0; col < count && !failed; col++)
            {
                int data = Read(start); if (data < 0) break;
                int ninth = ninePin ? Read(start) : 0; if (ninth < 0) break;
                int dots = data;
                if (mode == 2) dots &= ~last; // High-speed double density cannot fire adjacent horizontal dots.
                last = dots;
                if (x < right)
                {
                    for (int row = 0; row < 8; row++) if ((dots & (128 >> row)) != 0) Dot(x, y + row * 30);
                    if (ninePin && (ninth & 128) != 0) Dot(x, y + 240);
                    x += pitch;
                }
            }
        }
        private void GraphicsHeader(int mode, bool ninePin, long start)
        {
            int low = Read(start), high = Read(start);
            if (!failed) Graphics(mode, low + 256 * high, ninePin, start);
        }
        private void Escape(long start)
        {
            int command = Read(start); if (command < 0) return;
            int n;
            if (options.Printer == PrinterKind.Fx100 && (command is 'i' or 'j'))
            {
                n = Param(start);
                if (n >= 0) Diagnostic("FX100_UNSUPPORTED_COMMAND", $"ESC {(char)command} is documented for FX-80 only; parameter consumed without applying it.", start, true);
                return;
            }
            switch (command)
            {
                case '@': Reset(true); break;
                case 'E': Flush(); emphasis = true; elite = false; break;
                case 'F': Flush(); emphasis = false; break;
                case 'G': Flush(); doubleStrike = true; break;
                case 'H': Flush(); doubleStrike = false; break;
                case 'M': Flush(); elite = true; emphasis = proportional = false; break;
                case 'P': Flush(); elite = false; break;
                case '4': Flush(); italic = true; break;
                case '5': Flush(); italic = false; break;
                case '6': italicControls = true; break;
                case '7': italicControls = false; break;
                case '#': highBit = -1; break;
                case '=': highBit = 0; break;
                case '>': highBit = 128; break;
                case '0': spacing = 270; break;
                case '1': spacing = 210; break;
                case '2': spacing = 360; break;
                case '3': n = Param(start); if (n >= 0) spacing = n * 10; break;
                case 'A': n = Param(start); if (n >= 0) { if (n <= 85) spacing = n * 30; else Diagnostic("FX_PARAMETER", "ESC A accepts 0..85.", start, true); } break;
                case 'J': n = Param(start); if (n >= 0) Feed(n * 10); break;
                case 'j': n = Param(start); if (n >= 0) Feed(-n * 10); break;
                case 'T': Flush(); script = -1; break;
                case 'S': n = Param(start); if (n >= 0) { Flush(); script = Toggle(n, start) ? 1 : 0; proportional = false; } break;
                case '-': n = Param(start); if (n >= 0) { Flush(); underline = Toggle(n, start); } break;
                case 'W': n = Param(start); if (n >= 0) { Flush(); expanded = Toggle(n, start); if (!expanded) oneLineExpanded = false; } break;
                case 'p': n = Param(start); if (n >= 0) { Flush(); proportional = Toggle(n, start); if (proportional) { elite = emphasis = doubleStrike = compressed = false; script = -1; } } break;
                case '!':
                    n = Param(start); if (n < 0) break;
                    Flush(); elite = (n & 1) != 0; proportional = (n & 2) != 0;
                    compressed = (n & 4) != 0; emphasis = (n & 8) != 0;
                    doubleStrike = (n & 16) != 0; expanded = (n & 32) != 0;
                    italic = (n & 64) != 0; underline = (n & 128) != 0;
                    break;
                case 'R':
                    n = Param(start); if (n < 0) break;
                    if (n <= 8) { Flush(); country = n; if (n != 0) Once("FX_INTERNATIONAL_FONT", "International glyph shapes are approximations.", start); }
                    else Diagnostic("FX_PARAMETER", "International set must be 0..8.", start, true);
                    break;
                case 'C':
                    n = Param(start); if (n < 0) break; Flush();
                    if (n == 0) { n = Param(start); if (n >= 1 && n <= 22) SetForm(n * 2160, start); else if (!failed) Diagnostic("FX_PARAMETER", "Form length in inches must be 1..22.", start, true); }
                    else if (n <= 127) SetForm(n * spacing, start);
                    else Diagnostic("FX_PARAMETER", "Form length in lines must be 1..127.", start, true);
                    break;
                case 'N': n = Param(start); if (n >= 0) { if (n >= 1 && n <= 127 && n * spacing < formLength) skip = n * spacing; else Diagnostic("FX_PARAMETER", "Invalid perforation skip.", start, true); } break;
                case 'O': skip = 0; break;
                case 'D': Flush(); tabs = ReadTabs(start, 32, Pitch, Origin); break;
                case 'B': Flush(); vtabs[0] = ReadTabs(start, 16, spacing, 0); break;
                case 'b':
                    n = Param(start); if (n < 0) break;
                    var stops = ReadTabs(start, 16, spacing, 0);
                    if (n <= 7) vtabs[n] = stops; else Diagnostic("FX_PARAMETER", "Vertical tab channel must be 0..7.", start, true);
                    break;
                case '/': n = Param(start); if (n >= 0) { if (n <= 7) channel = n; else Diagnostic("FX_PARAMETER", "Vertical tab channel must be 0..7.", start, true); } break;
                case 'Q':
                    n = Param(start); if (n < 0) break;
                    if (n >= (elite ? 3 : Pitch == 126 ? 4 : 2) && n * Pitch <= Columns * 216 && Origin + n * Pitch > left)
                    { Cancel(); right = Origin + n * Pitch; x = left; }
                    else Diagnostic("FX_PARAMETER", "Right margin is outside printable width or left margin.", start, true);
                    break;
                case 'l':
                    n = Param(start); if (n < 0) break;
                    if (n <= (options.Printer == PrinterKind.Fx100 ? (elite ? 160 : Pitch == 126 ? 229 : 134) : (elite ? 93 : Pitch == 126 ? 133 : 78)) && Origin + n * Pitch < right) { Cancel(); left = Origin + n * Pitch; x = left; }
                    else Diagnostic("FX_PARAMETER", "Left margin must precede right margin.", start, true);
                    break;
                case 'K': case 'L': case 'Y': case 'Z': GraphicsHeader(densities[command], false, start); break;
                case '*': n = Param(start); if (n >= 0) GraphicsHeader(n, false, start); break;
                case '^': n = Param(start); if (n >= 0) GraphicsHeader(n, true, start); break;
                case '?':
                    int target = Param(start); n = Param(start);
                    if (!failed) { if (densities.ContainsKey(target) && n <= 6) densities[target] = n; else Diagnostic("FX_PARAMETER", "Invalid reassigned graphics command/density.", start, true); }
                    break;
                case '&':
                    int reserved = Param(start), first = Param(start), last = Param(start);
                    if (failed) break;
                    if (first > last) { Diagnostic("FX_PARAMETER", "Reversed RAM character range; synchronization lost.", start, true); failed = true; break; }
                    for (int code = first; code <= last && !failed; code++)
                    {
                        var glyph = new byte[12];
                        for (int i = 0; i < 12 && !failed; i++) { int value = Read(start); if (value >= 0) glyph[i] = (byte)value; }
                        if (!failed) ram[code] = glyph;
                    }
                    if (reserved != 0) Diagnostic("FX_PARAMETER", "ESC & reserved parameter must be zero.", start, true);
                    break;
                case '%':
                    n = Param(start); int extra = Param(start);
                    if (!failed) { Flush(); ramSelected = Toggle(n, start); if (extra != 0) Diagnostic("FX_PARAMETER", "ESC % reserved parameter must be zero.", start, true); }
                    break;
                case ':':
                    int a = Param(start), b = Param(start), c = Param(start);
                    if (!failed)
                    {
                        Flush(); ram.Clear();
                        for (int code = 32; code <= 126; code++)
                        {
                            var rows = Glyphs.Get((char)code);
                            var data = new byte[12]; data[0] = 128;
                            for (int row = 0; row < rows.Length; row++)
                                for (int column = 0; column < rows[row].Length; column++)
                                    if (rows[row][column] == '1') data[1 + column * 2] |= (byte)(128 >> row);
                            ram[code] = data;
                        }
                        Once("FX_ROM_COPY_APPROXIMATION", "ROM-to-RAM copy uses the built-in approximate glyph set.", start);
                        if ((a | b | c) != 0) Diagnostic("FX_PARAMETER", "ESC : reserved parameters must be zero.", start, true);
                    }
                    break;
                case 'i': n = Param(start); if (n >= 0) { Flush(); immediate = Toggle(n, start); } break;
                case 'I': n = Param(start); if (n >= 0) { printableControls = Toggle(n, start); } break;
                case 'U': case 's': n = Param(start); if (n >= 0) _ = Toggle(n, start); break;
                case '<': case '8': case '9': break; // Mechanical/sensor state has no effect on the captured raster.
                default:
                    Diagnostic("FX_UNKNOWN_ESC", $"Unknown FX-series command ESC 0x{command:X2}; stopped because payload length is unknown.", start, true);
                    failed = true; break;
            }
        }

        public RenderResult Run()
        {
            try
            {
                y = Origin; topOfForm = y;
                int value;
                while (!failed && (value = input.ReadByte()) >= 0)
                {
                    long at = offset++;
                    if (!selected) { if (value == 17) selected = true; continue; }
                    if (highBit >= 0) value = (value & 127) | highBit;
                    if (value == 27 || value == 155) { Escape(at); continue; }
                    if (value >= 128 && value < 160 && !italicControls) value -= 128;
                    switch (value)
                    {
                        case 0: case 7: break;
                        case 8: Flush(); x = Math.Max(left, x - Advance); break;
                        case 9: Flush(); var stop = tabs.FirstOrDefault(t => t > x && t < right); if (stop != 0) x = stop; break;
                        case 10: Feed(spacing); break;
                        case 11:
                            Flush(); var next = vtabs.GetValueOrDefault(channel, []).FirstOrDefault(t => topOfForm + t > y);
                            if (next > 0) Feed(topOfForm + next - y); else FormFeed(); break;
                        case 12: FormFeed(); break;
                        case 13: Flush(); x = left; oneLineExpanded = false; break;
                        case 14: Flush(); oneLineExpanded = true; break;
                        case 15: Flush(); compressed = true; break;
                        case 17: selected = true; break;
                        case 18: Flush(); compressed = false; break;
                        case 19: selected = false; break;
                        case 20: Flush(); oneLineExpanded = false; break;
                        case 24: Cancel(); break;
                        case 127: Delete(); break;
                        default:
                            if (value >= 32) Queue(value, at);
                            else if (printableControls)
                            {
                                Diagnostic("FX_CONTROL_GLYPH_MISSING", $"No verified ROM glyph for printable control 0x{value:X2}; rendering a replacement box.", at, true);
                                Queue(value, at);
                            }
                            else Diagnostic("FX_IGNORED_CONTROL", $"Unassigned control 0x{value:X2} ignored.", at);
                            break;
                    }
                }
                Flush(); if (dirty) result.Pages.Add(bitmap.Copy());
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        public void Dispose() { }
    }
}
