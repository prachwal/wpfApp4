using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfApp4.Emu.Devices.Printers;

/// <summary>Batch interpreter for a 1520 IEC secondary-address byte stream.</summary>
public static class Plotter1520
{
    public sealed record InputEvent(int SecondaryAddress, byte[] Data);
    public static RenderResult Render(Stream input, RenderOptions options)
    {
        using var data = new MemoryStream(); input.CopyTo(data);
        var result = RenderEvents([new(options.SecondaryAddress, data.ToArray())], options);
        result.InputFormat = "raw";
        return result;
    }
    public static RenderResult RenderJson(Stream input, RenderOptions options)
    {
        var events = new List<InputEvent>();
        try
        {
            using var json = JsonDocument.Parse(input);
            foreach (var item in json.RootElement.GetProperty("events").EnumerateArray())
                events.Add(new(item.GetProperty("secondaryAddress").GetInt32(), item.GetProperty("data").GetBytesFromBase64()));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Invalid 1520 events JSON: expected events with secondaryAddress and base64 data.", ex);
        }
        var result = RenderEvents(events, options);
        result.InputFormat = "events-json";
        return result;
    }
    public static RenderResult RenderEvents(IEnumerable<InputEvent> events, RenderOptions options)
    {
        if (options.Printer != PrinterKind.Commodore1520) throw new ArgumentException("1520 profile required.");
        // Apply the same size and DPI limits used by the general interpreter.
        var (w,h) = options.DimensionsMm;
        if (!double.IsFinite(w) || !double.IsFinite(h) || h <= 0 || h > 5000 || options.Dpi is < 36 or > 1200 ||
            Math.Ceiling(w * options.Dpi / 25.4) * Math.Ceiling(h * options.Dpi / 25.4) > 100_000_000)
            throw new ArgumentOutOfRangeException(nameof(options));
        var result = new RenderResult { Printer = "Commodore1520", InputFormat = "events" };
        var page = new VectorPage();
        var pending = new StringBuilder(); int? active = null; long offset = 0, start = 0;
        double x = 0, y = 0, originX = 0, originY = 0, paperY = 10;
        int color = 0, size = 2, rotation = 0, dash = 0; bool lower = false, quote = false, fontWarned = false, clipWarned = false;
        string[] colors = ["#000000", "#0000cc", "#008000", "#cc0000"];
        void Diagnostic(string code, string message, long at, bool error = true)
        {
            result.Diagnostics.Add(new(at, code, message, error));
            if (error && options.Strict) throw new InvalidDataException($"{code} at byte offset {at}: {message}");
        }
        void FinishPage()
        {
            if (page.Strokes.Count == 0) return;
            // The real roll can move backwards. Shift a drawing that extends above
            // the initial origin onto the virtual paper before splitting it.
            double minY=page.Strokes.Min(line=>Math.Min(line.Y1,line.Y2));
            double shift=minY<0 ? 2.54-minY : 0;
            double maxY=page.Strokes.Max(line=>Math.Max(line.Y1,line.Y2))+shift;
            double needed=Math.Max(1,Math.Ceiling(maxY/h));
            if (needed > 10000) throw new InvalidDataException("Plot exceeds the 10,000 page limit; choose a taller page.");
            int count=(int)needed;
            for(int index=0;index<count;index++)
            {
                double top=index*h, bottom=(index+1)*h;
                var section=new VectorPage();
                foreach(var line in page.Strokes)
                {
                    double low=Math.Min(line.Y1,line.Y2)+shift, high=Math.Max(line.Y1,line.Y2)+shift;
                    if(high < top || low > bottom) continue;
                    section.Strokes.Add(line with { Y1=line.Y1+shift-top, Y2=line.Y2+shift-top });
                }
                result.VectorPages.Add(section);
                var bitmap = new PageBitmap((int)Math.Ceiling(w * options.Dpi / 25.4), (int)Math.Ceiling(h * options.Dpi / 25.4));
                foreach (var line in section.Strokes)
                    bitmap.DrawLine(line.X1, line.Y1, line.X2, line.Y2, line.WidthMm, line.DashSteps * .2, Math.Min(w, 96), options.Dpi / 25.4, bitmap.ColorIndex(line.Color));
                result.Pages.Add(bitmap);
            }
            page = new VectorPage();
        }
        void Draw(double x1, double y1, double x2, double y2, int pattern = -1)
        {
            if (!clipWarned && (Math.Min(x1,x2)<0 || Math.Max(x1,x2)>480 || Math.Max(x1,x2)*.2>w))
            {
                Diagnostic("1520_PAPER_CLIPPED", "A stroke extends beyond the printable width; it will be clipped.", offset > 0 ? offset-1 : 0, false);
                clipWarned = true;
            }
            page.Strokes.Add(new(x1*.2, paperY-y1*.2, x2*.2, paperY-y2*.2, colors[color], .25, pattern < 0 ? dash : pattern));
        }
        void Text(byte b, long at)
        {
            if (b == 13 || b == 10) { x=0; paperY += size * 2 - y*.2; y=0; originX=originY=0; quote=false; if(paperY+size*2>h){FinishPage();paperY=10;} return; }
            if (b == 141) { x=0; return; }
            if (b == 34) quote=!quote;
            if (b < 32 && !quote) return;
            char ch = (char)(b & 127);
            if (ch is >= 'A' and <= 'Z' && (((b & 128) != 0) ^ lower)) ch = char.ToLowerInvariant(ch);
            if (!fontWarned) { Diagnostic("1520_FONT_APPROXIMATION", "Text uses an authored bitmap-derived stroke approximation, not the original plotter font.", at, false); fontWarned=true; }
            if (!Glyphs.TryGet(ch, out var rows)) { Diagnostic("1520_GLYPH_MISSING", $"No approximation for byte 0x{b:X2}.", at); rows=Glyphs.Get('?'); }
            for (int row=0;row<7;row++) for(int col=0;col<5;col++) if(rows[row][col]=='1')
            {
                double dx = col * size, dy = -row * size;
                double ax = rotation == 0 ? x+dx : x-dy, ay = rotation == 0 ? y+dy : y+dx;
                Draw(ax,ay,ax+size*.65,ay,0);
            }
            x += 6 * size;
            if(x>=480){x=0;paperY+=size*2;if(paperY+size*2>h){FinishPage();paperY=10;}}
        }
        void Command(string raw, long at)
        {
            raw = raw.Replace('\u001d', ' ');
            var match=Regex.Match(raw, @"^\s*([HIMDRJ])\s*(?:([+-]?(?:\d+(?:\.\d*)?|\.\d+))(?:\s*[,;]\s*|\s+)([+-]?(?:\d+(?:\.\d*)?|\.\d+)))?\s*$", RegexOptions.CultureInvariant);
            if(!match.Success){Diagnostic("1520_COMMAND_INVALID",$"Invalid plot command: {raw}",at);return;}
            char cmd=match.Groups[1].Value[0];
            if (cmd is 'M' or 'R' or 'D' or 'J' && !match.Groups[2].Success) { Diagnostic("1520_COMMAND_INVALID", "Two coordinates are required.",at); return; }
            double a=match.Groups[2].Success?double.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture):0;
            double b=match.Groups[3].Success?double.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture):0;
            if(!double.IsFinite(a)||!double.IsFinite(b)||Math.Abs(a)>998||Math.Abs(b)>998){Diagnostic("1520_COORDINATE_RANGE","Coordinate outside supported -998..998 range.",at);return;}
            a=Math.Truncate(a); b=Math.Truncate(b);
            switch(cmd)
            {
                case 'H': x=0;y=0;break;
                case 'I': originX=x;originY=y;break;
                case 'M': x=a;y=b;break;
                case 'R': x=originX+a;y=originY+b;break;
                case 'D': Draw(x,y,a,b);x=a;y=b;break;
                case 'J': Draw(x,y,originX+a,originY+b);x=originX+a;y=originY+b;break;
            }
        }
        void Complete(int sa, long at)
        {
            string text=pending.ToString();pending.Clear();
            if(sa==1){Command(text,at);return;}
            if(sa==7){FinishPage(); x=y=originX=originY=0;paperY=10;color=rotation=dash=0;size=2;lower=quote=false;return;}
            if(!int.TryParse(text.Trim(), NumberStyles.Integer,CultureInfo.InvariantCulture,out int n) || n<0){Diagnostic("1520_SETTING_INVALID",$"Invalid setting for secondary address {sa}: {text}",at);return;}
            switch(sa){case 2:color=n%4;break;case 3:size=1<<(n%4);break;case 4:rotation=n%2;break;case 5:dash=n%16;break;case 6:lower=(n%2)!=0;break;}
        }
        try
        {
            foreach(var item in events)
            {
                if(item.SecondaryAddress is <0 or >7 || item.Data is null) throw new ArgumentException("Each 1520 event requires secondaryAddress 0..7 and data.");
                if (!result.SecondaryAddresses.Contains(item.SecondaryAddress)) result.SecondaryAddresses.Add(item.SecondaryAddress);
                if(active.HasValue && active!=item.SecondaryAddress && pending.Length>0){Diagnostic("1520_TRUNCATED", "Secondary address changed before a carriage return.",start);pending.Clear();}
                active=item.SecondaryAddress;
                foreach(byte value in item.Data)
                {
                    var at=offset++;
                    if(active==0){Text(value,at);continue;}
                    if(pending.Length==0)start=at;
                    if(value==13){Complete(active.Value,start);continue;}
                    if(pending.Length>=256){Diagnostic("1520_COMMAND_TOO_LONG","Command exceeds 256 bytes.",start);pending.Clear();continue;}
                    pending.Append((char)value);
                }
            }
            if(pending.Length>0)Diagnostic("1520_TRUNCATED","Input ended before carriage return.",start);
            FinishPage(); return result;
        }
        catch { result.Dispose(); throw; }
    }
}
