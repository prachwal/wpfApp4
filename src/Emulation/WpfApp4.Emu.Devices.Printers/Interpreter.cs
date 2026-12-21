namespace WpfApp4.Emu.Devices.Printers;

public static class PrinterInterpreter
{
    public static RenderResult Render(Stream input, RenderOptions options)
    {
        if (!input.CanRead) throw new ArgumentException("Input stream is not readable.", nameof(input));
        if (!Enum.IsDefined(options.Printer) || !Enum.IsDefined(options.Paper)) throw new ArgumentOutOfRangeException(nameof(options),"Unknown printer or paper profile.");
        if (options.Dpi is < 36 or > 1200) throw new ArgumentOutOfRangeException(nameof(options));
        if (!double.IsFinite(options.PageHeightMm)||options.PageHeightMm<=0||options.PageHeightMm>5000) throw new ArgumentOutOfRangeException(nameof(options));
        if (options.Printer == PrinterKind.Commodore1520 ? options.SecondaryAddress is < 0 or > 7 : options.SecondaryAddress is not (0 or 7)) throw new ArgumentOutOfRangeException(nameof(options), "Printer secondary address is 0 or 7.");
        if (options.Printer == PrinterKind.Mps803 && options.Mps803LineSpacing is not (6 or 8)) throw new ArgumentOutOfRangeException(nameof(options), "MPS-803 line spacing must be 6 or 8 LPI.");
        if (!Enum.IsDefined(options.Nl10Mode)) throw new ArgumentOutOfRangeException(nameof(options));
        var (width,height)=options.DimensionsMm;
        if(Math.Ceiling(width*options.Dpi/25.4)*Math.Ceiling(height*options.Dpi/25.4)>100_000_000) throw new ArgumentOutOfRangeException(nameof(options),"Page exceeds 100 million pixels.");
        return options.Printer switch { PrinterKind.Mps801 => Mps801(input, options), PrinterKind.Mps803 => Mps803Parser.Render(input, options), PrinterKind.StarNl10 => Nl10Parser.Render(input, options), PrinterKind.Fx80 or PrinterKind.Fx100 => Fx80Parser.Render(input, options), PrinterKind.SordPt5 => SordPt5Parser.Render(input, options), PrinterKind.Commodore1520 => Plotter1520.Render(input, options), PrinterKind.Centronics or PrinterKind.Rs232 => throw new ArgumentException("Transport profiles do not render; select a printer profile for rendering."), _ => throw new ArgumentOutOfRangeException(nameof(options)) };
    }
    private static RenderResult Begin(RenderOptions o, out RasterPage page)
    {
        var r=new RenderResult { Printer=o.Printer.ToString() }; page=new RasterPage(o); return r;
    }
    private static void SavePage(RenderResult r, ref RasterPage p, RenderOptions o, ref bool hasContent)
    {
        if(hasContent)r.Pages.Add(p.Bitmap.Copy());
        var next=new RasterPage(o);next.CopySettingsFrom(p);p.Dispose();p=next;hasContent=false;
    }
    private static void Report(RenderResult r, RenderOptions o, long offset, string code, string message, bool error=false)
    {
        var d=new Diagnostic(offset,code,message,error); r.Diagnostics.Add(d);
        if(o.Strict && error) throw new InvalidDataException($"{code} at byte offset {offset}: {message}");
    }
    private static void Finish(RenderResult r, RasterPage p, bool seen)
    { if(seen) r.Pages.Add(p.Bitmap.Copy()); p.Dispose(); }
    private static RenderResult Mps801(Stream stream, RenderOptions o)
    {
        var r=Begin(o,out var p); long at=0; bool has=false, quote=false, reverse=false, bitImage=false, escape=false; bool initialBusiness=o.SecondaryAddress==7,business=initialBusiness,fontWarned=false; var warnedGraphics=new HashSet<byte>(); int repeat=1, pending=0; var chars=new List<byte>(2); int b;
        if(initialBusiness)Report(r,o,0,"MPS_SA7_GLYPHS_APPROX","Secondary address 7 starts in business mode; built-in character shapes are original approximations, not printer ROM glyphs.");
        void AdvanceLine(float amount)
        {
            if(p.Y+amount+238>p.Height-216)SavePage(r,ref p,o,ref has);
            else p.LineFeed(amount);
        }
        void EnsureTextPosition()
        {
            if(p.X+p.Cell>216+80*216)AdvanceLine(360);
            if(p.Y+238>p.Height-216)SavePage(r,ref p,o,ref has);
        }
        void DrawDot(byte value,long offset)
        {
            if(p.X+36>216+480*36)AdvanceLine(240);
            if(p.Y+238>p.Height-216)SavePage(r,ref p,o,ref has);
            p.DotColumn(value,false,36,34,7);has=true;
        }
        void PrintText(byte value,long offset)
        {
            if(!fontWarned){Report(r,o,offset,"MPS_FONT_APPROXIMATION","MPS-801 text glyphs are original 5x7 approximations, not verified printer ROM bitmaps.");fontWarned=true;}
            EnsureTextPosition();
            if(!p.Print(value))Report(r,o,offset,"MPS_GLYPH_MISSING",$"No synthetic glyph for character 0x{value:X2}; replacement box was drawn.",true);
            has=true;
        }
        void Graphic(byte value,long offset,bool reverseGlyph=false)
        {
            if(!fontWarned){Report(r,o,offset,"MPS_FONT_APPROXIMATION","MPS-801 glyphs are original approximations, not verified printer ROM bitmaps.");fontWarned=true;}
            EnsureTextPosition();
            var mapped=p.PrintPetGraphic(value,reverseGlyph||reverse);has=true;
            if(!mapped)Report(r,o,offset,"MPS_GLYPH_MISSING",$"PETSCII graphic 0x{value:X2} has no authored stand-in; a replacement box was drawn.",true);
            if(warnedGraphics.Add(value))Report(r,o,offset,"MPS_GRAPHICS_APPROX",$"PETSCII graphic 0x{value:X2} uses an authored approximation, not MPS-801 ROM data.");
        }
        try
        {
        while((b=stream.ReadByte())>=0)
        {
            long here=at++;
            if(pending!=0)
            {
                switch(pending)
                {
                    case 1: repeat=Math.Max(1,b);pending=2;continue;
                    case 2: for(int i=0;i<repeat;i++)DrawDot((byte)b,here);repeat=1;pending=0;continue;
                    case 3: chars.Add((byte)b); if(chars.Count<2)continue; if(chars[0] is >=48 and <=57&&chars[1] is >=48 and <=57)p.SetCharacterPosition((chars[0]-48)*10+chars[1]-48);else Report(r,o,here,"MPS_BAD_TAB","CHR$(16) requires two ASCII decimal digits.",true);chars.Clear();pending=0;has=true;continue;
                    case 4: chars.Add((byte)b);if(chars.Count<2)continue;p.SetDotColumnPosition((chars[0]<<8)|chars[1]);chars.Clear();pending=0;escape=false;has=true;continue;
                    case 5: if(b==16){pending=4;continue;} Report(r,o,here,"MPS_UNKNOWN_ESC",$"Unsupported MPS-801 escape follower 0x{b:X2}; synchronization is unknown.",true);pending=0;escape=false;continue;
                }
            }
            if(escape){escape=false;if(b==16){pending=4;chars.Clear();continue;}Report(r,o,here,"MPS_UNKNOWN_ESC",$"Unsupported MPS-801 escape follower 0x{b:X2}; synchronization is unknown. Parsing stopped.",true);break;}
            if(b==10){AdvanceLine(bitImage?240:360);has=true;continue;}
            if(b==13){AdvanceLine(bitImage?240:360);p.SetLineSpacing(360);bitImage=false;quote=false;reverse=false;business=initialBusiness;p.SetReverse(false);has=true;continue;}
            if(b==34){PrintText((byte)'"',here);quote=!quote;p.SetReverse(reverse);continue;}
            if(quote && (b<32 || b is >=128 and <=159)){p.SetReverse(true);PrintText((byte)'?',here);p.SetReverse(reverse);Report(r,o,here,"MPS_QUOTED_CONTROL_APPROX","Quoted control is shown as a reversed question-mark glyph; exact control glyph ROM is unavailable.");continue;}
            if(bitImage && b>=128){DrawDot((byte)b,here);continue;}
            if(!quote)
            {
                switch(b)
                {
                    case 8:bitImage=true;p.SetLineSpacing(240);has=true;continue;
                    case 15:bitImage=false;p.SetLineSpacing(360);p.SetExpanded(false);has=true;continue;
                    case 14:p.SetExpanded(true);has=true;continue;
                    case 26:if(bitImage){pending=1;has=true;continue;}break;
                    case 16:pending=3;chars.Clear();has=true;continue;
                    case 27:escape=true;has=true;continue;
                    case 17:business=true;has=true;continue;
                    case 18:reverse=true;p.SetReverse(true);has=true;continue;
                    case 145:business=false;has=true;continue;
                    case 146:reverse=false;p.SetReverse(false);has=true;continue;
                }
            }
            if(b is >=32 and <=64 || b is >=91 and <=96)
            {
                PrintText((byte)b,here);
                continue;
            }
            if(b is >=65 and <=90)
            {
                PrintText((byte)(business?('a'+b-65):b),here);continue;
            }
            if(b is >=97 and <=122)
            {
                if(business)PrintText((byte)('A'+b-97),here);else Graphic((byte)b,here);
                continue;
            }
            if(b is >=193 and <=218)
            {
                if(business)PrintText((byte)('A'+b-193),here);else Graphic((byte)b,here);
                continue;
            }
            if(b>=127)Graphic((byte)b,here,b>=225&&b<=250);
        }
        if(pending!=0||escape) Report(r,o,at,"MPS_TRUNCATED","Input ended inside a multi-byte MPS-801 command.",true);
        Finish(r,p,has); return r;
        }
        catch { p.Dispose();r.Dispose();throw; }
    }
}
