
namespace WpfApp4.Emu.Devices.Printers;

public enum PrinterKind { Mps801, Fx80, Commodore1520, Centronics, Fx100, Mps803, StarNl10, Rs232, SordPt5 }
public enum PrinterTransport { Iec, Centronics, Sio, Ieee488, ZxPrinter }
public enum Nl10CharacterMode { Cbm, Ascii }
public enum PaperKind { A4, Letter, Continuous, Fanfold }
public sealed record RenderOptions(PrinterKind Printer, PaperKind Paper = PaperKind.A4,
    double PageHeightMm = 279.4, int Dpi = 300, int SecondaryAddress = 0, bool Strict = false,
    int Mps803LineSpacing = 6, Nl10CharacterMode Nl10Mode = Nl10CharacterMode.Cbm)
{
    public (double Width, double Height) DimensionsMm => Paper switch
    {
        PaperKind.A4 => (210, 297), PaperKind.Letter => (215.9, 279.4), PaperKind.Fanfold => (381, 279.4), _ => (Printer == PrinterKind.Fx100 ? 381 : 210, PageHeightMm)
    };
}
public sealed record Diagnostic(long Offset, string Code, string Message, bool IsError = false);
public sealed record VectorStroke(double X1, double Y1, double X2, double Y2, string Color, double WidthMm, int DashSteps = 0);
public sealed class VectorPage
{
    public List<VectorStroke> Strokes { get; } = new();
}
public sealed class RenderResult : IDisposable
{
    public List<PageBitmap> Pages { get; } = new();
    public List<VectorPage> VectorPages { get; } = new();
    public List<Diagnostic> Diagnostics { get; } = new();
    public string Printer { get; init; } = "";
    public string InputFormat { get; set; } = "raw";
    public List<int> SecondaryAddresses { get; } = new();
    public void Dispose() => Pages.Clear();
}

/// <summary>Deterministic 5x7 raster glyphs. Unknown and non-ASCII characters render as a box.</summary>
internal static class Glyphs
{
    private static readonly Dictionary<char, string[]> Map = Build();
    private static readonly Dictionary<int,string[]> PetGraphics = new()
    {
        [0xC1]=new[]{"00100","01110","11111","11111","01110","00100","00100"}, // spade
        [0xD3]=new[]{"00000","01010","11111","11111","01110","00100","00000"}, // heart
        [0xDA]=new[]{"00100","01110","11111","11111","01110","00100","00000"}, // diamond
        [0xD8]=new[]{"00000","01110","11111","11111","01110","00100","01110"}, // club
        [0x60]=new[]{"00000","00000","00000","11111","00000","00000","00000"},
        [0x6A]=new[]{"00100","00100","00100","00100","00100","00100","00100"},
        [0x6B]=new[]{"10101","01010","10101","01010","10101","01010","10101"},
        [0x6C]=new[]{"11111","11111","11111","00000","00000","00000","00000"},
        [0x6D]=new[]{"00000","00000","00000","11111","11111","11111","11111"},
        [0x6E]=new[]{"11100","11100","11100","11100","11100","11100","11100"},
        [0x6F]=new[]{"00111","00111","00111","00111","00111","00111","00111"},
        [0x70]=new[]{"10000","10000","10000","10000","10000","10000","10000"},
        [0x71]=new[]{"00001","00001","00001","00001","00001","00001","00001"},
        [0x72]=new[]{"10001","10001","10001","10001","10001","10001","10001"},
        [0x73]=new[]{"11111","00000","00000","11111","00000","00000","11111"},
        [0x74]=new[]{"10000","10000","10000","11111","10000","10000","10000"},
        [0x75]=new[]{"00100","00100","00100","11111","00100","00100","00100"},
        [0x76]=new[]{"10001","10001","10001","11111","10001","10001","10001"},
        [0x77]=new[]{"10101","10101","10101","00000","10101","10101","10101"},
        [0x78]=new[]{"00000","00000","00000","11111","11111","11111","11111"},
        [0x79]=new[]{"11111","11111","11111","00000","00000","00000","00000"},
        [0x7A]=new[]{"11000","11000","11000","11000","11000","11000","11000"},
        [0x7B]=new[]{"00011","00011","00011","00011","00011","00011","00011"},
        [0x7C]=new[]{"11111","10000","10000","10000","10000","10000","10000"},
        [0x7D]=new[]{"11111","00001","00001","00001","00001","00001","00001"},
        [0x7E]=new[]{"11111","10001","10001","10001","10001","10001","11111"}
    };
    private static Dictionary<char,string[]> Build()
    {
        var d = new Dictionary<char,string[]>();
        void A(char c, params string[] rows) => d[c] = rows;
        A(' ',"00000","00000","00000","00000","00000","00000","00000");
        string[] digits={"01110/10001/10011/10101/11001/10001/01110","00100/01100/00100/00100/00100/00100/01110","01110/10001/00001/00010/00100/01000/11111","11110/00001/00001/01110/00001/00001/11110","00010/00110/01010/10010/11111/00010/00010","11111/10000/10000/11110/00001/00001/11110","01110/10000/10000/11110/10001/10001/01110","11111/00001/00010/00100/01000/01000/01000","01110/10001/10001/01110/10001/10001/01110","01110/10001/10001/01111/00001/00001/01110"};
        for(int i=0;i<10;i++) d[(char)('0'+i)]=digits[i].Split('/');
        string[] letters={"01110/10001/10001/11111/10001/10001/10001","11110/10001/10001/11110/10001/10001/11110","01111/10000/10000/10000/10000/10000/01111","11110/10001/10001/10001/10001/10001/11110","11111/10000/10000/11110/10000/10000/11111","11111/10000/10000/11110/10000/10000/10000","01111/10000/10000/10111/10001/10001/01111","10001/10001/10001/11111/10001/10001/10001","01110/00100/00100/00100/00100/00100/01110","00001/00001/00001/00001/10001/10001/01110","10001/10010/10100/11000/10100/10010/10001","10000/10000/10000/10000/10000/10000/11111","10001/11011/10101/10101/10001/10001/10001","10001/11001/10101/10011/10001/10001/10001","01110/10001/10001/10001/10001/10001/01110","11110/10001/10001/11110/10000/10000/10000","01110/10001/10001/10001/10101/10010/01101","11110/10001/10001/11110/10100/10010/10001","01111/10000/10000/01110/00001/00001/11110","11111/00100/00100/00100/00100/00100/00100","10001/10001/10001/10001/10001/10001/01110","10001/10001/10001/10001/10001/01010/00100","10001/10001/10001/10101/10101/10101/01010","10001/10001/01010/00100/01010/10001/10001","10001/10001/01010/00100/00100/00100/00100","11111/00001/00010/00100/01000/10000/11111"};
        for(int i=0;i<26;i++) d[(char)('A'+i)]=letters[i].Split('/');
        string[] lower={"00000/00000/01110/00001/01111/10001/01111","10000/10000/10110/11001/10001/10001/11110","00000/00000/01111/10000/10000/10000/01111","00001/00001/01101/10011/10001/10001/01111","00000/00000/01110/10001/11111/10000/01110","00110/01001/01000/11100/01000/01000/01000","00000/00000/01111/10001/01111/00001/11110","10000/10000/10110/11001/10001/10001/10001","00100/00000/01100/00100/00100/00100/01110","00010/00000/00110/00010/00010/10010/01100","10000/10000/10010/10100/11000/10100/10010","01100/00100/00100/00100/00100/00100/01110","00000/00000/11010/10101/10101/10101/10101","00000/00000/10110/11001/10001/10001/10001","00000/00000/01110/10001/10001/10001/01110","00000/00000/11110/10001/11110/10000/10000","00000/00000/01111/10001/01111/00001/00001","00000/00000/10111/11000/10000/10000/10000","00000/00000/01111/10000/01110/00001/11110","01000/01000/11100/01000/01000/01001/00110","00000/00000/10001/10001/10001/10011/01101","00000/00000/10001/10001/10001/01010/00100","00000/00000/10001/10001/10101/10101/01010","00000/00000/10001/01010/00100/01010/10001","00000/00000/10001/10001/01111/00001/11110","00000/00000/11111/00010/00100/01000/11111"};
        for(int i=0;i<26;i++) d[(char)('a'+i)]=lower[i].Split('/');
        A('-',"00000","00000","00000","11111","00000","00000","00000"); A('_',"00000","00000","00000","00000","00000","00000","11111");
        A('.',"00000","00000","00000","00000","00000","00110","00110"); A(',',"00000","00000","00000","00000","00110","00110","00100");
        A(':',"00000","00110","00110","00000","00110","00110","00000"); A(';',"00000","00110","00110","00000","00110","00110","00100");
        A('!',"00100","00100","00100","00100","00100","00000","00100"); A('?',"01110","10001","00001","00010","00100","00000","00100");
        A('/',"00001","00010","00010","00100","01000","01000","10000"); A('\\',"10000","01000","01000","00100","00010","00010","00001");
        A('(',"00010","00100","01000","01000","01000","00100","00010"); A(')',"01000","00100","00010","00010","00010","00100","01000");
        A('=',"00000","00000","11111","00000","11111","00000","00000"); A('+',"00000","00100","00100","11111","00100","00100","00000");
        A('*',"00000","10101","01110","11111","01110","10101","00000"); A('"',"01010","01010","01010","00000","00000","00000","00000");
        A('\'',"00100","00100","00000","00000","00000","00000","00000"); A('<',"00010","00100","01000","10000","01000","00100","00010");
        A('>',"01000","00100","00010","00001","00010","00100","01000"); A('[',"01110","01000","01000","01000","01000","01000","01110");
        A(']',"01110","00010","00010","00010","00010","00010","01110"); A('%',"11001","11010","00100","01000","10110","00110","00000");
        A('#',"01010","11111","01010","01010","11111","01010","00000"); A('@',"01110","10001","10111","10101","10111","10000","01111");
        A('$',"00100","01111","10100","01110","00101","11110","00100"); A('&',"01100","10010","10100","01000","10101","10010","01101");
        A('^',"00100","01010","10001","00000","00000","00000","00000"); A('`',"01000","00100","00000","00000","00000","00000","00000");
        A('{',"00011","00100","00100","11000","00100","00100","00011"); A('|',"00100","00100","00100","00100","00100","00100","00100");
        A('}',"11000","00100","00100","00011","00100","00100","11000"); A('~',"00000","00000","01001","10110","00000","00000","00000");
        A('ä',"01010","00000","01110","00001","01111","10001","01111"); A('ö',"01010","00000","01110","10001","10001","10001","01110");
        A('ü',"01010","00000","10001","10001","10001","10011","01101"); A('é',"00100","01000","01110","10001","11111","10000","01110");
        A('è',"01000","00100","01110","10001","11111","10000","01110"); A('à',"00010","00100","01110","00001","01111","10001","01111");
        A('ù',"01000","00100","10001","10001","10001","10011","01101"); A('ñ',"01010","10100","10110","11001","10001","10001","10001");
        A('Ä',"01010","01110","10001","11111","10001","10001","10001"); A('Ö',"01010","01110","10001","10001","10001","10001","01110");
        A('Ü',"01010","10001","10001","10001","10001","10001","01110"); A('Å',"00100","01110","10001","11111","10001","10001","10001");
        A('Æ',"00111","01000","11110","01001","11111","01001","01001"); A('Ø',"01110","10011","10101","10101","11001","10001","01110");
        A('£',"00110","01001","01000","11100","01000","01000","11111"); A('¥',"10001","01010","11111","00100","11111","00100","00100");
        A('§',"01111","10000","01110","10001","01110","00001","11110"); A('ß',"01100","10010","10010","10100","10010","10010","11100");
        return d;
    }
    public static bool TryGet(char c,out string[] rows)=>Map.TryGetValue(c,out rows!);
    public static string[] Get(char c) => TryGet(c,out var rows)?rows:new[]{"11111","10001","10001","10001","10001","10001","11111"};
    public static bool TryGetPetGraphic(byte code,out string[] rows)
    {
        return PetGraphics.TryGetValue(code,out rows!);
    }
}

internal sealed class RasterPage : IDisposable
{
    public PageBitmap Bitmap { get; }
    private readonly int dpi;
    private readonly PrinterKind printer;
    private readonly double mmHeight;
    // Printer coordinates use 2160 units per inch so the common 1/216 and
    // 1/120 inch pitches stay exact, independent of output DPI.
    private float x, y;
    private float lineSpacing;
    private float characterPitch=216;
    private float baseCharacterPitch=216;
    private bool expanded;
    private bool reverse;
    private double Scale => dpi / 2160.0;
    private void Fill(double left, double top, double width, double height, bool ink = true) =>
        Bitmap.FillRect(left, top, width, height, Scale, ink ? PageBitmap.Ink : PageBitmap.Paper);
    public float X { get=>x; set=>x=value; }
    public float Y { get=>y; set=>y=value; }
    public float Cell => characterPitch;
    public float Width => Bitmap.Width*2160f/dpi;
    public float Height => Bitmap.Height*2160f/dpi;
    public float LineSpacing => lineSpacing;
    public bool Ink => Bitmap.HasInk;
    public RasterPage(RenderOptions options)
    {
        var (w,h)=options.DimensionsMm; dpi=options.Dpi; mmHeight=h; printer=options.Printer;
        Bitmap=new PageBitmap((int)Math.Ceiling(w*dpi/25.4),(int)Math.Ceiling(h*dpi/25.4)); lineSpacing=360;
        x=216; y=216;
    }
    public void SetReverse(bool value)=>reverse=value;
    public bool Print(byte b, bool petscii=false)
    {
        char c;
        if(petscii && b>126) c='\u25a1';
        else c=b is >=32 and <=126 ? (char)b : ' ';
        bool mapped=b is >=32 and <=126 && Glyphs.TryGet(c,out _);
        if(b is >=32 and <=126) DrawGlyph(c);
        x+=Cell; if(x>Bitmap.Width*2160f/dpi-Cell) { x=216; y+=lineSpacing; }
        return mapped;
    }
    private static readonly string[] MissingGlyph={"11111","10001","10001","10001","10001","10001","11111"};
    public bool PrintPetGraphic(byte code,bool reverseDisplay=false)
    {
        var prior=reverse;reverse=reverseDisplay;
        var mapped=Glyphs.TryGetPetGraphic(code,out var rows);
        DrawRows(mapped?rows:MissingGlyph);
        reverse=prior;
        x+=Cell;if(x>Width-Cell){x=216;y+=lineSpacing;}
        return mapped;
    }
    private void DrawGlyph(char c)
    {
        DrawRows(Glyphs.Get(c));
    }
    private void DrawRows(string[] rows)
    {
        float dot=(printer is PrinterKind.Mps801 or PrinterKind.Mps803?36:18)*(characterPitch/216); float dy=printer==PrinterKind.Mps803?30:printer==PrinterKind.Mps801?34:18; float ox=x,oy=y;
        if(reverse) Fill(ox,oy,Cell,dy*7);
        for(int r=0;r<7;r++) for(int col=0;col<5;col++) if(rows[r][col]=='1')
            Fill(ox+col*dot,oy+r*dy,dot,dot,!reverse);
    }
    public void DotColumn(byte data, bool msbTop=false, float xPitch=34, float yPitch=34, int bits=7) { for(int row=0;row<bits;row++) if((data&(1<<(msbTop?(bits-1-row):row)))!=0) Fill(x,y+row*yPitch,xPitch,yPitch); x+=xPitch; }
    public void SetPosition(float positionX,float positionY){x=positionX;y=positionY;}
    public void LineFeed(float? step=null, bool carriageReturn=true) { if(carriageReturn)x=216; y+=step??lineSpacing; }
    public void CarriageReturn()=>x=216;
    public void Backspace()=>x=Math.Max(216,x-Cell);
    public void Tab(int columns=8) { var origin=216; var n=(int)Math.Floor((x-origin)/Cell); x=origin+((n/columns)+1)*columns*Cell; }
    public void SetLineSpacing(float value)=>lineSpacing=value;
    public void SetPitch(float units){baseCharacterPitch=Math.Max(1,units);characterPitch=baseCharacterPitch*(expanded?2:1);}
    public void SetExpanded(bool value){expanded=value;characterPitch=baseCharacterPitch*(expanded?2:1);}
    public void CopySettingsFrom(RasterPage other)
    {
        lineSpacing=other.lineSpacing;baseCharacterPitch=other.baseCharacterPitch;
        characterPitch=other.characterPitch;expanded=other.expanded;reverse=other.reverse;
    }
    public void SetDotColumnPosition(int dots, int pitch=36) => x=216+dots*pitch;
    public void SetCharacterPosition(int characters)=>x=216+characters*216;
    public void Reset(){x=216;y=216;lineSpacing=360;reverse=false;characterPitch=baseCharacterPitch=216;expanded=false;}
    public void Dispose(){}
}
