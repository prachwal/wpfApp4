using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Chips.C64.VicII;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje raster IRQ, bad lines i zmianę koloru ramki układu VIC-II.</summary>
public sealed class VicIIRasterDemo : ChipDemo
{
    private static ReadOnlySpan<uint> Palette => CycleVicIIHost.DefaultPalette;
    private byte[] _memory = new byte[0x4000];
    private byte[] _color = new byte[0x400];
    private CycleVicIIHost _vic = new(_ => 0, _ => 0);
    private int _nextLine;
    private int _irqCount;
    private bool _lastBa;
    private int CyclesPerLine => Values["region"] == 0 ? C64VicIITimingProfile.Pal6569.CyclesPerLine : C64VicIITimingProfile.Ntsc6567R8.CyclesPerLine;
    private int RasterLines => Values["region"] == 0 ? C64VicIITimingProfile.Pal6569.LinesPerFrame : C64VicIITimingProfile.Ntsc6567R8.LinesPerFrame;
    public override string Id => "vic2.raster";
    public override string Chip => "VIC-II";
    public override string Group => "Commodore";
    public override string Title => "VIC-II — raster IRQ i bad lines";
    public override string Description => "Pokazuje raster IRQ, sygnał BA i kolorowe paski układu VIC-II.";
    public override long ClockHz => Values["region"] == 0 ? 985_248 : 1_022_727;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("rasterLine", "Linia IRQ", DemoParameterKind.Number, 100, 0, 311),
        new("barColor", "Kolor ramki", DemoParameterKind.Number, 2, 0, 15),
        new("region", "Region", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0,"PAL"),new(1,"NTSC")]),
        new("yscroll", "Y scroll", DemoParameterKind.Number, 3, 0, 7)
    ];

    protected override void OnReset() => Configure();

    protected override void OnStep(long cycles)
    {
        for (long i = 0; i < cycles; i++)
        {
            _vic.Advance(1);
            var ba = _vic.BaLow;
            if (ba != _lastBa) { Record("BA", ba ? "LOW" : "HIGH"); Trace("BA", TraceKind.Digital, ClockHz, ba ? 0 : 1); _lastBa = ba; }
            if (_vic.Irq) HandleRasterIrq();
        }
    }

    protected override void OnParameterChanged(string key, double value) => Configure();

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        foreach (var raster in new[] { 0, 100, 255, 300 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vic = CreateVic(ntsc: false, 3);
            SetRasterCompare(vic, raster);
            vic.Write(0x1A, 1);
            var irqLines = new List<int>();
            for (var cycle = 0; cycle < C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame * 2; cycle++)
            {
                vic.Advance(1);
                if (!vic.Irq) continue;
                irqLines.Add(vic.RasterLine);
                vic.Write(0x19, 1);
            }
            yield return DemoCheck.True($"Raster IRQ w linii {raster}, 2 ramki", irqLines.SequenceEqual([raster, raster]), $"{raster}, {raster}", string.Join(", ", irqLines));
        }

        var palFrames = CountFrames(ntsc: false, 985_248);
        var ntscFrames = CountFrames(ntsc: true, 1_022_727);
        yield return DemoCheck.True("Częstotliwość ramek PAL/NTSC", Math.Abs(palFrames - 50) <= 1 && Math.Abs(ntscFrames - 60) <= 1, "PAL 50 ±1, NTSC 60 ±1", $"PAL={palFrames}, NTSC={ntscFrames}");

        var badLineVic = CreateVic(ntsc: false, 3);
        badLineVic.Advance(0x33L * C64VicIITimingProfile.Pal6569.CyclesPerLine);
        var baCycles = 0;
        for (var cycle = 0; cycle < C64VicIITimingProfile.Pal6569.CyclesPerLine; cycle++) { badLineVic.Advance(1); if (badLineVic.BaLow) baCycles++; }
        yield return DemoCheck.Equal("BA nisko przez 43 takty bad line", 43, baCycles);

        var frameVic = CreateVic(ntsc: false, 3);
        var barColor = (int)values["barColor"];
        frameVic.Write(0x20, (byte)barColor);
        frameVic.Advance(C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
        var rasterPixelY = frameVic.BorderTop + (101 - 0x33);
        yield return DemoCheck.Equal("Kolor ramki w wierszu N+1", Palette[barColor], frameVic.FrameBuffer[rasterPixelY * frameVic.FrameWidth]);
        frameVic.Write(0x1A, 1); frameVic.Write(0x12, 1); frameVic.Advance(C64VicIITimingProfile.Pal6569.CyclesPerLine + 1);
        var beforeClear = frameVic.Irq; frameVic.Write(0x19, 1);
        yield return DemoCheck.True("Zapis jedynki w D019 kasuje IRQ", beforeClear && !frameVic.Irq, "IRQ wyzerowane", $"IRQ={frameVic.Irq}");

        // Licznik linii: D012 to młodsze 8 bitów, D011 b7 to bit 8 (linia 300 = 0x12C -> D012=0x2C, b7=1).
        var lineVic = CreateVic(ntsc: false, 3);
        lineVic.Advance(300L * C64VicIITimingProfile.Pal6569.CyclesPerLine);
        var lineLow = lineVic.Read(0x12); var lineHigh = (lineVic.Read(0x11) & 0x80) != 0;
        yield return DemoCheck.True("Licznik linii: D012 i D011 b7 dla linii 300", lineLow == 0x2C && lineHigh, "D012=2C, D011 b7=1", $"D012={lineLow:X2}, b7={lineHigh}");

        // 6567R8 (NTSC): 263 linie po 65 taktów; raster wraca do 0 po 263. linii, a na linii 262 ma jeszcze wartość 262.
        var ntscWrap = CreateVic(ntsc: true, 3);
        ntscWrap.Advance(262L * 65);
        var ntscLastLine = ntscWrap.RasterLine;
        ntscWrap.Advance(65);
        yield return DemoCheck.True("NTSC 6567R8: 263 linie po 65 taktów", ntscLastLine == 262 && ntscWrap.RasterLine == 0 && ntscWrap.FrameCount == 1, "linia 262, potem 0 i klatka 1", $"linia {ntscLastLine}, potem {ntscWrap.RasterLine}, klatka {ntscWrap.FrameCount}");

        // Podział ekranu: raster IRQ w linii 120 przełącza D011 na bitmapę, więc wiersze po podziale różnią się od zwykłego tekstu, a wcześniejsze nie.
        var plain = SplitFrame(split: false);
        var split = SplitFrame(split: true);
        var width = CreateVic(ntsc: false, 3).FrameWidth;
        var top = CreateVic(ntsc: false, 3).BorderTop;
        var splitRow = top + (120 - 0x33);
        var rowsAbove = plain.AsSpan(0, (splitRow - 1) * width).SequenceEqual(split.AsSpan(0, (splitRow - 1) * width));
        var rowsBelow = !plain.AsSpan((splitRow + 8) * width, 8 * width).SequenceEqual(split.AsSpan((splitRow + 8) * width, 8 * width));
        yield return DemoCheck.True("Podział ekranu: wiersze nad linią IRQ bez zmian, pod nią tryb bitmapy", rowsAbove && rowsBelow, "nad: równe, pod: różne", $"nad równe={rowsAbove}, pod różne={rowsBelow}");

        // Ramka: 312 linii PAL, po ostatniej linii licznik klatek rośnie o 1 i raster wraca do 0.
        var wrapVic = CreateVic(ntsc: false, 3);
        wrapVic.Advance(311L * C64VicIITimingProfile.Pal6569.CyclesPerLine); var beforeWrap = wrapVic.FrameCount;
        wrapVic.Advance(C64VicIITimingProfile.Pal6569.CyclesPerLine);
        yield return DemoCheck.True("Ramka PAL: 312 linii, licznik klatek +1", beforeWrap == 0 && wrapVic.FrameCount == 1 && wrapVic.RasterLine == 0, "klatka po 312 linii, raster=0", $"przed={beforeWrap}, po={wrapVic.FrameCount}, linia={wrapVic.RasterLine}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("D011",0x11,_vic.Read(0x11)),new("D012",0x12,_vic.Read(0x12)),new("D019",0x19,_vic.Read(0x19)),new("D01A",0x1A,_vic.Read(0x1A)),new("RASTER",0x12,(byte)_vic.RasterLine)];
    protected override DemoFrame? ReadFrame() => VicIIFrames.Frame(_vic, Cycle);
    protected override string? ReadText() => $"Raster {_vic.RasterLine} / {RasterLines}; IRQ {_irqCount}";

    private void Configure()
    {
        _memory = new byte[0x4000]; _color = new byte[0x400];
        Array.Fill(_color, (byte)1);
        Array.Fill(_memory, (byte)1, 0x400, 1000);
        Array.Fill(_memory, (byte)0xAA, 0x1008, 8);
        _vic = CreateVic(Values["region"] != 0, (int)Values["yscroll"]);
        _irqCount = 0; _lastBa = false;
        _nextLine = (int)Values["rasterLine"];
        SetRasterCompare(_vic, _nextLine);
        _vic.Write(0x20, (byte)Values["barColor"]);
        _vic.Write(0x1A, 1);
    }

    private void HandleRasterIrq()
    {
        Record("IRQ", $"linia {_vic.RasterLine}");
        Trace("IRQ", TraceKind.Digital, ClockHz, 1);
        _irqCount++;
        _vic.Write(0x20, (byte)(((int)Values["barColor"] + _irqCount - 1) & 0x0F));
        _nextLine = (_nextLine + 8) % RasterLines;
        SetRasterCompare(_vic, _nextLine);
        _vic.Write(0x19, 1);
        Trace("IRQ", TraceKind.Digital, ClockHz, 0);
    }

    private CycleVicIIHost CreateVic(bool ntsc, int yscroll)
    {
        _memory[0x18] = _memory[0x19] = _memory[0x1A] = 0;
        var vic = new CycleVicIIHost(address => _memory[address & 0x3FFF], address => _color[address & 0x3FF], ntsc);
        vic.Write(0x18, 0x14);
        vic.Write(0x11, (byte)(0x10 | yscroll));
        vic.Write(0x16, 0x08);
        return vic;
    }

    private uint[] SplitFrame(bool split)
    {
        var vic = CreateVic(ntsc: false, 3);
        Array.Fill(_color, (byte)1);
        Array.Fill(_memory, (byte)1, 0x400, 1000);
        Array.Fill(_memory, (byte)0x3C, 0x1008, 8);
        if (split)
        {
            SetRasterCompare(vic, 120);
            vic.Write(0x1A, 1);
        }
        var changed = false;
        for (var cycle = 0; cycle < C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame + 10; cycle++)
        {
            vic.Advance(1);
            if (!split || !vic.Irq || changed) continue;
            vic.Write(0x11, (byte)(vic.Read(0x11) | 0x20));
            vic.Write(0x19, 1);
            changed = true;
        }
        return vic.FrameBuffer.ToArray();
    }

    private static void SetRasterCompare(CycleVicIIHost vic, int line)
    {
        vic.Write(0x11, (byte)(0x10 | (line >= 256 ? 0x80 : 0) | (vic.Read(0x11) & 7)));
        vic.Write(0x12, (byte)line);
    }

    private static int CountFrames(bool ntsc, long clockHz)
    {
        var cyclesPerLine = ntsc ? C64VicIITimingProfile.Ntsc6567R8.CyclesPerLine : C64VicIITimingProfile.Pal6569.CyclesPerLine;
        var vic = new CycleVicIIHost(_ => 0, _ => 0, ntsc);
        var frames = 0; long remaining = clockHz;
        while (remaining > 0)
        {
            var step = Math.Min(remaining, cyclesPerLine - vic.RasterCycle + 1);
            var previousLine = vic.RasterLine;
            vic.Advance(step); remaining -= step;
            if (vic.RasterLine < previousLine) frames++;
        }
        return frames;
    }
}

/// <summary>Pokazuje pozycjonowanie sprite'ów VIC-II, priorytet, tryby pikseli i kolizje.</summary>
public sealed class VicIISpritesDemo : ChipDemo
{
    private const uint SpriteColor = 0xFF813338;
    private readonly byte[] _memory = new byte[0x4000];
    private readonly byte[] _color = new byte[0x400];
    private CycleVicIIHost _vic = new(_ => 0, _ => 0);
    private int _sprite0X = 100, _sprite0Y = 100, _sprite1X = 180, _sprite1Y = 100;
    public override string Id => "vic2.sprites";
    public override string Chip => "VIC-II";
    public override string Group => "Commodore";
    public override string Title => "VIC-II — duszki i kolizje";
    public override string Description => "Rysuje duszki w ramce i wykrywa kolizje układu VIC-II.";
    public override long ClockHz => 985_248;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Leds | DemoCapabilities.Pad;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("sprite0X","X duszka 0",DemoParameterKind.Number,100,0,511), new("sprite0Y","Y duszka 0",DemoParameterKind.Number,100,0,255),
        new("sprite1X","X duszka 1",DemoParameterKind.Number,180,0,511), new("sprite1Y","Y duszka 1",DemoParameterKind.Number,100,0,255),
        new("priority","Za tłem",DemoParameterKind.Toggle,0), new("irqMask","Maska IRQ",DemoParameterKind.Choice,6,0,6,Choices:[new(0,"brak"),new(2,"MBC"),new(4,"MMC"),new(6,"obie")])
    ];

    protected override void OnReset() => Configure(false);
    protected override void OnStep(long cycles)
    {
        var previousIrq = _vic.Irq;
        _vic.Advance(cycles);
        if (!previousIrq && _vic.Irq) Record("IRQ", $"D019={_vic.Read(0x19):X2}");
        Trace("IRQ", TraceKind.Digital, ClockHz, _vic.Irq ? 1 : 0);
    }
    protected override void OnParameterChanged(string key,double value) => Configure(false);
    protected override void OnPad(DemoPad pad)
    {
        _sprite0X = Math.Clamp(_sprite0X + (pad.Buttons.HasFlag(JoystickButtons.Left) ? -4 : 0) + (pad.Buttons.HasFlag(JoystickButtons.Right) ? 4 : 0), 0, 511);
        _sprite0Y = Math.Clamp(_sprite0Y + (pad.Buttons.HasFlag(JoystickButtons.Up) ? -2 : 0) + (pad.Buttons.HasFlag(JoystickButtons.Down) ? 2 : 0), 0, 255);
        SetPosition(_vic, 0, _sprite0X, _sprite0Y);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("D015",0x15,_vic.Read(0x15)),new("D01E",0x1E,_vic.SpriteSpriteCollision),new("D01F",0x1F,_vic.SpriteBackgroundCollision),new("D019",0x19,_vic.Read(0x19)),new("D010",0x10,_vic.Read(0x10))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("MMC",_vic.SpriteSpriteCollision!=0,LedColor.Amber),new("MBC",_vic.SpriteBackgroundCollision!=0,LedColor.Amber),new("IRQ",_vic.Irq,LedColor.Red)];
    protected override DemoFrame? ReadFrame() => VicIIFrames.Frame(_vic, Cycle);
    protected override string? ReadText() => "VIC: dwa sprite'y, kolizje i sterowanie padem";

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string,double> values,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vic=CreateVic(false); SetPosition(vic,0,100,100); vic.Write(0x15,1); RenderFrame(vic);
        var spritePixels=CountPixels(vic.FrameBuffer,SpriteColor);
        var expectedX=108; var expectedY=vic.BorderTop+(101-0x33);
        yield return DemoCheck.True("Sprite 0 renderuje 24×21 pikseli",spritePixels==504&&vic.FrameBuffer[expectedY*vic.FrameWidth+expectedX]==SpriteColor,$"504 piksele od ({expectedX},{expectedY})",$"{spritePixels} pikseli, ({expectedX},{expectedY})={vic.FrameBuffer[expectedY*vic.FrameWidth+expectedX]:X8}");

        vic=CreateVic(false); SetPosition(vic,0,100,100); SetPosition(vic,1,180,100); vic.Write(0x15,3); RenderFrame(vic);
        yield return DemoCheck.Equal("Oddzielne sprite'y nie kolidują",(byte)0,vic.Read(0x1E));

        vic=CreateVic(false); SetPosition(vic,0,100,100); SetPosition(vic,1,100,100); vic.Write(0x15,3); vic.Write(0x1A,4); RenderFrame(vic);
        var irq=vic.Irq; var collision=vic.Read(0x1E); var collisionIrq=(vic.Read(0x19)&4)!=0; var cleared=vic.Read(0x1E)==0;
        yield return DemoCheck.True("Kolizja sprite-sprite i IRQ D019 b2",collision==3&&collisionIrq&&irq&&cleared,"D01E=03, IRQ=1, drugi odczyt=00",$"D01E={collision:X2}, D019 b2={collisionIrq}, IRQ={irq}, clear={cleared}");

        vic=CreateVic(true); SetPosition(vic,0,100,100); vic.Write(0x15,1); vic.Write(0x1A,2); RenderFrame(vic);
        var backgroundIrqLatch=vic.Irq; var background=vic.Read(0x1F); var backgroundIrq=(vic.Read(0x19)&2)!=0; var backgroundCleared=vic.Read(0x1F)==0;
        yield return DemoCheck.True("Kolizja sprite-tło i IRQ D019 b1",(background&1)!=0&&backgroundIrq&&backgroundIrqLatch&&backgroundCleared,"D01F b0=1, IRQ=1, drugi odczyt=00",$"D01F={background:X2}, IRQ={backgroundIrq}, clear={backgroundCleared}");

        vic=CreateVic(true); SetPosition(vic,0,100,100); vic.Write(0x15,1); vic.Write(0x1B,1); RenderFrame(vic);
        var priorityPixel=vic.FrameBuffer[expectedY*vic.FrameWidth+expectedX];
        yield return DemoCheck.Equal("Priorytet M0DP zachowuje piksel tła",0xFFFFFFFFu,priorityPixel);

        // D01B działa per sprite, ale pierwszeństwo między sprite'ami ma niższy numer: sprite 0 za tłem zasłania sprite 1 przed tłem, a potem sam znika za znakiem.
        vic=CreateVic(true); SetPosition(vic,0,100,100); SetPosition(vic,1,100,100); vic.Write(0x15,3); vic.Write(0x1B,1); RenderFrame(vic);
        yield return DemoCheck.Equal("D01B b0 = 1: sprite 0 za tłem ukrywa też sprite 1",0xFFFFFFFFu,vic.FrameBuffer[(expectedY+10)*vic.FrameWidth+expectedX+8]);
        vic=CreateVic(true); SetPosition(vic,0,100,100); SetPosition(vic,1,100,100); vic.Write(0x15,3); vic.Write(0x1B,2); RenderFrame(vic);
        yield return DemoCheck.Equal("D01B b1 = 1: sprite 0 przed tłem widoczny nad znakiem",SpriteColor,vic.FrameBuffer[(expectedY+10)*vic.FrameWidth+expectedX+8]);

        // Tło multicolor: pary bitów 00 i 01 to tło (brak kolizji), 10 i 11 to pierwszy plan (kolizja D01F).
        foreach (var (pattern,expected,label) in new[]{((byte)0x55,0,"01 = tło"),((byte)0xAA,1,"10 = pierwszy plan")})
        {
            vic=CreateVic(true); Array.Fill(_color,(byte)9); Array.Fill(_memory,pattern,0x1008,8);
            vic.Write(0x16,0x18); SetPosition(vic,0,100,100); vic.Write(0x15,1); RenderFrame(vic);
            yield return DemoCheck.Equal($"Znak multicolor, pary {label}: D01F b0 = {expected}",expected,vic.Read(0x1F)&1);
        }

        vic=CreateVic(false); SetPosition(vic,0,280,100); vic.Write(0x15,1); RenderFrame(vic);
        yield return DemoCheck.Equal("D010 rozszerza pozycję X ponad 255",SpriteColor,vic.FrameBuffer[expectedY*vic.FrameWidth+288]);

        vic=CreateVic(false); SetPosition(vic,0,100,100); vic.Write(0x1D,1); vic.Write(0x15,1); RenderFrame(vic);
        yield return DemoCheck.Equal("Rozciągnięcie X podwaja piksele",1008,CountPixels(vic.FrameBuffer,SpriteColor));

        vic=CreateVic(false); SetPosition(vic,0,100,100); vic.Write(0x1C,1); vic.Write(0x25,5); vic.Write(0x26,6); _memory[0x2000]=0x6C; _memory[0x2001]=0; _memory[0x2002]=0; vic.Write(0x15,1); RenderFrame(vic);
        yield return DemoCheck.True("Tryb multicolor używa trzech kolorów",vic.FrameBuffer[expectedY*vic.FrameWidth+108]==0xFF56AC4D&&vic.FrameBuffer[expectedY*vic.FrameWidth+110]==SpriteColor&&vic.FrameBuffer[expectedY*vic.FrameWidth+112]==0xFF2E2C9B,"D025/D027/D026 na kolejnych parach","sprawdzone piksele 0, 2 i 4");

        // D017 b0: rozciągnięcie Y duszka 21 wierszy -> 42 linie rastra (linie 101..142 = wiersze ramki expectedY..expectedY+41).
        vic=CreateVic(false); SetPosition(vic,0,100,100); vic.Write(0x15,1); vic.Write(0x17,1); RenderFrame(vic);
        var expandedPixels=CountPixels(vic.FrameBuffer,SpriteColor);
        var lastRow = expectedY + 41;
        yield return DemoCheck.True("Rozciągnięcie Y podwaja wiersze duszka", expandedPixels==1008&&vic.FrameBuffer[lastRow*vic.FrameWidth+expectedX]==SpriteColor&&vic.FrameBuffer[(lastRow+1)*vic.FrameWidth+expectedX]!=SpriteColor, $"24×42 = 1008 pikseli, ostatni wiersz {lastRow}, wiersz {lastRow+1} wolny", $"{expandedPixels} pikseli");
    }

    private void Configure(bool foreground)
    {
        _sprite0X=(int)Values["sprite0X"];_sprite0Y=(int)Values["sprite0Y"];_sprite1X=(int)Values["sprite1X"];_sprite1Y=(int)Values["sprite1Y"];
        _vic=CreateVic(foreground);_vic.Write(0x15,3);
        SetPosition(_vic,0,_sprite0X,_sprite0Y);SetPosition(_vic,1,_sprite1X,_sprite1Y);
        _vic.Write(0x1B,(byte)(Values["priority"]!=0?1:0));_vic.Write(0x1A,(byte)Values["irqMask"]);
    }

    private CycleVicIIHost CreateVic(bool foreground)
    {
        PrepareMemory(foreground);
        var vic=new CycleVicIIHost(address=>_memory[address&0x3FFF],address=>_color[address&0x3FF]);
        vic.Write(0x18,0x14);vic.Write(0x11,0x1B);vic.Write(0x16,0x08);vic.Write(0x21,0);
        vic.Write(0x27,2);vic.Write(0x28,3);vic.Write(0x25,5);vic.Write(0x26,6);
        return vic;
    }

    private void PrepareMemory(bool foreground)
    {
        Array.Clear(_memory);Array.Fill(_color,(byte)1);_memory[0x7F8]=0x80;_memory[0x7F9]=0x81;
        Array.Fill(_memory,(byte)0xFF,0x2000,63);
        for(var row=0;row<21;row++){_memory[0x2040+row*3]=0x01;_memory[0x2041+row*3]=row==10?(byte)0xFF:(byte)0x80;_memory[0x2042+row*3]=0x00;}
        if(foreground){Array.Fill(_memory,(byte)1,0x400,1000);Array.Fill(_memory,(byte)0xFF,0x1008,8);}
        else
        {
            _memory[0x400]=2;_memory[0x401]=3;_memory[0x402]=4;
            byte[][] glyphs=[[0x81,0x81,0x81,0x42,0x42,0x24,0x24,0x18],[0x7E,0x18,0x18,0x18,0x18,0x18,0x18,0x7E],[0x3C,0x42,0x40,0x40,0x40,0x42,0x3C,0x00]];
            for(var glyph=0;glyph<glyphs.Length;glyph++) Array.Copy(glyphs[glyph],0,_memory,0x1010+glyph*8,8);
        }
    }

    private static void SetPosition(CycleVicIIHost vic,int sprite,int x,int y)
    {
        vic.Write((uint)(sprite*2),(byte)x);vic.Write((uint)(sprite*2+1),(byte)y);
        var msb=vic.Read(0x10);vic.Write(0x10,(byte)(x>=256?msb|1<<sprite:msb&~(1<<sprite)));
    }

    private static void RenderFrame(CycleVicIIHost vic) => vic.Advance(2L * C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
    private static int CountPixels(ReadOnlySpan<uint> pixels,uint color){var count=0;foreach(var pixel in pixels)if(pixel==color)count++;return count;}
}

/// <summary>Pokazuje tryby grafiki VIC-II (tekst hires/multicolor, ECM, bitmapa hires/multicolor) na znanej zawartości pamięci i sprawdza piksele.</summary>
public sealed class VicIIModesDemo : ChipDemo
{
    private static ReadOnlySpan<uint> Palette => CycleVicIIHost.DefaultPalette;
    private static readonly string[] ModeNames = ["tekst hires", "tekst multicolor", "ECM", "bitmapa hires", "bitmapa multicolor"];
    // Glif znaku 1: wiersze 0x81, 0x42... (wiersz 0 = tusz na pikselach 0 i 7).
    private static readonly byte[] Glyph = [0x81,0x42,0x24,0x18,0x18,0x24,0x42,0x81];
    private readonly byte[] _memory = new byte[0x4000];
    private readonly byte[] _color = new byte[0x400];
    private CycleVicIIHost _vic = new(_ => 0, _ => 0);
    public override string Id => "vic2.modes";
    public override string Chip => "VIC-II";
    public override string Group => "Commodore";
    public override string Title => "VIC-II — tryby grafiki";
    public override string Description => "Rysuje tekst, ECM i bitmapy VIC-II ze znanej zawartości pamięci i sprawdza piksele każdego trybu.";
    public override long ClockHz => 985_248;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Tryb", DemoParameterKind.Choice, 0, 0, 4, Choices: ModeNames.Select((name, index) => new DemoChoice(index, name)).ToArray()),
    ];

    protected override void OnReset() => Configure();
    protected override void OnStep(long cycles) => _vic.Advance(cycles);
    protected override void OnParameterChanged(string key, double value) { if (key == "mode") Configure(); }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("D011", 0x11, _vic.Read(0x11)), new("D016", 0x16, _vic.Read(0x16)), new("D018", 0x18, _vic.Read(0x18)), new("D021", 0x21, _vic.Read(0x21)), new("D022", 0x22, _vic.Read(0x22))];
    protected override DemoFrame? ReadFrame() => VicIIFrames.Frame(_vic, Cycle);
    protected override string? ReadText() => $"Tryb: {ModeNames[(int)Values["mode"]]}";

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hires = Render(0);
        var hiresOk = Pixel(hires, 0, 0) == Palette[2] && Pixel(hires, 1, 0) == Palette[0] && Pixel(hires, 7, 0) == Palette[2] && Pixel(hires, 1, 1) == Palette[2] && Pixel(hires, 6, 1) == Palette[2];
        yield return DemoCheck.True("Tekst hires: glif 1 w kolorze z RAM kolorów", hiresOk, "wiersz 0 (0x81): x=0,7; wiersz 1 (0x42): x=1,6 w tuszu; reszta tło", $"{Pixel(hires, 0, 0):X8} {Pixel(hires, 1, 0):X8} {Pixel(hires, 1, 1):X8}");

        var multi = Render(1);
        yield return DemoCheck.True("Tekst multicolor: pary 00/01/10/11 = D021, D022, D023, RAM kolorów", Pixel(multi, 0, 0) == Palette[0] && Pixel(multi, 2, 0) == Palette[2] && Pixel(multi, 4, 0) == Palette[5] && Pixel(multi, 6, 0) == Palette[3], "czarny, czerwony (D022), zielony (D023), cyjan (RAM 3)", $"{Pixel(multi, 0, 0):X8} {Pixel(multi, 2, 0):X8} {Pixel(multi, 4, 0):X8} {Pixel(multi, 6, 0):X8}");

        var ecm = Render(2);
        yield return DemoCheck.True("ECM: tło z D022 dla kodu znaku 0x41, znak = 0x41 & 3F", Pixel(ecm, 0, 0) == Palette[2] && Pixel(ecm, 1, 0) == Palette[7], "x=0 tusz (RAM kolorów), x=1 tło D022 (żółty)", $"{Pixel(ecm, 0, 0):X8} {Pixel(ecm, 1, 0):X8}");

        var bitmap = Render(3);
        yield return DemoCheck.True("Bitmapa hires: tusz z górnego nibble, tło z dolnego", Pixel(bitmap, 0, 0) == Palette[5] && Pixel(bitmap, 1, 0) == Palette[1], "x=0 zielony (5), x=1 biały (1)", $"{Pixel(bitmap, 0, 0):X8} {Pixel(bitmap, 1, 0):X8}");

        var multiBitmap = Render(4);
        yield return DemoCheck.True("Bitmapa multicolor: 00=D021, 01=górny nibble, 10=dolny, 11=RAM kolorów", Pixel(multiBitmap, 0, 0) == Palette[6] && Pixel(multiBitmap, 2, 0) == Palette[3] && Pixel(multiBitmap, 4, 0) == Palette[2] && Pixel(multiBitmap, 6, 0) == Palette[0], "niebieski (11), cyjan (10), czerwony (01), czarny (00)", $"{Pixel(multiBitmap, 0, 0):X8} {Pixel(multiBitmap, 2, 0):X8} {Pixel(multiBitmap, 4, 0):X8} {Pixel(multiBitmap, 6, 0):X8}");

        // ECM razem z BMM jest trybem nieprawidłowym: okno 320x200 jest czarne mimo bitmapy z tuszem.
        var invalidMemory = new byte[0x4000]; var invalidColor = new byte[0x400];
        var invalid = Create(3, invalidMemory, invalidColor);
        invalid.Write(0x11, 0x7B);
        invalid.Advance(2L * C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
        var litInvalid = 0;
        for (var y = 0; y < 200; y++) for (var x = 0; x < 320; x++) if (Pixel(invalid, x, y) != Palette[0]) litInvalid++;
        yield return DemoCheck.Equal("ECM+BMM (tryb nieprawidłowy): okno czarne", 0, litInvalid);

        var geometry = Render(0);
        var width = geometry.FrameWidth;
        yield return DemoCheck.True("Okno 320 px po 32 px ramki z lewej", geometry.FrameBuffer[geometry.BorderTop * width + 31] == Palette[6] && geometry.FrameBuffer[geometry.BorderTop * width + 32] != Palette[6], "x=31 ramka (D020=6), x=32 pierwszy piksel okna", $"{geometry.FrameBuffer[geometry.BorderTop * width + 31]:X8}/{geometry.FrameBuffer[geometry.BorderTop * width + 32]:X8}");
    }

    private void Configure() => _vic = Create((int)Values["mode"], _memory, _color);

    // Stan pamięci dla trybu: znak 1 w ekranie $400 (kolor RAM 2 albo 0x0B), bitmapa w $2000 (tryb bitmapowy), D018 i D011 (YSCROLL=3).
    private static CycleVicIIHost Create(int mode, byte[] memory, byte[] color)
    {
        Array.Clear(memory); Array.Clear(color);
        var bitmap = mode is 3 or 4;
        Array.Copy(Glyph, 0, memory, 0x1008, 8);
        if (mode == 1) memory[0x1008] = 0x1B; // MC: wiersz 0 = pary 00 01 10 11
        memory[0x400] = mode switch { 2 => 0x41, 3 => 0x51, 4 => 0x23, _ => 1 };
        color[0] = mode switch { 0 => 2, 1 => 0x0B, 2 => 2, _ => 6 };
        if (bitmap) memory[0x2000] = mode == 3 ? (byte)0x80 : (byte)0xE4;

        var vic = new CycleVicIIHost(address => memory[address & 0x3FFF], address => color[address & 0x3FF]);
        vic.Write(0x18, (byte)(bitmap ? 0x18 : 0x14));
        vic.Write(0x11, (byte)(mode switch { 2 => 0x5B, 3 or 4 => 0x3B, _ => 0x1B }));
        vic.Write(0x16, (byte)(mode is 1 or 4 ? 0x18 : 0x08));
        vic.Write(0x20, 6); vic.Write(0x21, 0);
        vic.Write(0x22, (byte)(mode == 1 ? 2 : 7)); vic.Write(0x23, 5);
        return vic;
    }

    private static CycleVicIIHost Render(int mode)
    {
        var vic = Create(mode, new byte[0x4000], new byte[0x400]);
        vic.Advance(2L * C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
        return vic;
    }

    private static uint Pixel(CycleVicIIHost vic, int x, int y) => vic.FrameBuffer[(vic.BorderTop + y) * vic.FrameWidth + vic.BorderLeft + x];
}

internal static class VicIIFrames
{
    /// <summary>Ramka VIC-II na ekranie 4:3: piksel nie jest kwadratowy (ok. 0,94), więc podajemy proporcję piksela zamiast rozciągać obraz.</summary>
    public static DemoFrame Frame(CycleVicIIHost vic, long version)
        => new(vic.FrameWidth, vic.FrameHeight, vic.FrameBuffer.ToArray(), version, 4d / 3 * vic.FrameHeight / vic.FrameWidth);
}
