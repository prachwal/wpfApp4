using System.Text;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public class Plotter1520Tests
{
    static readonly RenderOptions Options = new(PrinterKind.Commodore1520, Dpi: 72);
    static Plotter1520.InputEvent Event(int sa,string data) => new(sa,Encoding.ASCII.GetBytes(data));

    [Fact]
    public void AbsoluteAndRelativeCommandsMoveWithoutInkAndDrawColoredLines()
    {
        using var result = Plotter1520.RenderEvents([Event(2,"1\r"),Event(1,"M10,-10\rI\rJ20,-10\rR0,0\rD40,-30\rH\r")],Options);
        var lines=Assert.Single(result.VectorPages).Strokes;
        Assert.Equal(2,lines.Count);
        Assert.Equal("#0000cc",lines[0].Color);
        Assert.Equal((2d,12d,6d,14d),(lines[0].X1,lines[0].Y1,lines[0].X2,lines[0].Y2));
        Assert.Equal((2d,12d,8d,16d),(lines[1].X1,lines[1].Y1,lines[1].X2,lines[1].Y2));
        Assert.Single(result.Pages);
    }
    [Fact]
    public void DifferentInputChunksProduceIdenticalState()
    {
        var events = new[] { Event(2,"3\r"),Event(1,"M0,-10\rD40,-10\rD40,-40\r") };
        using var whole = Plotter1520.RenderEvents(events,Options);
        var chunks = events.SelectMany(e=>e.Data.Select(b=>new Plotter1520.InputEvent(e.SecondaryAddress,[b])));
        using var split = Plotter1520.RenderEvents(chunks,Options);
        Assert.Equal(whole.VectorPages[0].Strokes,split.VectorPages[0].Strokes);
        Assert.Equal(whole.Diagnostics,split.Diagnostics);
    }
    [Fact]
    public void SettingsChangePenAndStrokePattern()
    {
        using var result = Plotter1520.RenderEvents([Event(2,"2\r"),Event(5,"3\r"),Event(1,"D20,-20\r")],Options);
        var line=Assert.Single(Assert.Single(result.VectorPages).Strokes);
        Assert.Equal("#008000",line.Color);Assert.Equal(3,line.DashSteps);
    }
    [Fact]
    public void TextSizeRotationAndLowercaseChangeOutput()
    {
        using var normal = Plotter1520.RenderEvents([Event(0,"A")],Options);
        using var changed = Plotter1520.RenderEvents([Event(3,"2\r"),Event(4,"1\r"),Event(6,"1\r"),Event(0,"A")],Options);
        Assert.NotEqual(normal.VectorPages[0].Strokes,changed.VectorPages[0].Strokes);
        Assert.Contains(changed.Diagnostics,d=>d.Code=="1520_FONT_APPROXIMATION");
    }
    [Fact]
    public void ShiftBitAndCaseModeSelectOppositeLetterForms()
    {
        using var uppercase=Plotter1520.RenderEvents([new(0,[65])],Options);
        using var shifted=Plotter1520.RenderEvents([new(0,[193])],Options);
        using var business=Plotter1520.RenderEvents([Event(6,"1\r"),new(0,[65])],Options);
        using var businessShifted=Plotter1520.RenderEvents([Event(6,"1\r"),new(0,[193])],Options);
        Assert.Equal(uppercase.VectorPages[0].Strokes,businessShifted.VectorPages[0].Strokes);
        Assert.Equal(shifted.VectorPages[0].Strokes,business.VectorPages[0].Strokes);
        Assert.NotEqual(uppercase.VectorPages[0].Strokes,shifted.VectorPages[0].Strokes);
    }
    [Fact]
    public void TruncatedCommandReportsOffsetAndStrictModeThrows()
    {
        using var result = Plotter1520.RenderEvents([Event(1,"M10,")],Options);
        Assert.Contains(result.Diagnostics,d=>d.Code=="1520_TRUNCATED" && d.Offset==0 && d.IsError);
        Assert.Throws<InvalidDataException>(()=>Plotter1520.RenderEvents([Event(1,"M10,")],Options with { Strict=true }));
    }
    [Fact]
    public void InvalidSecondarySwitchIsReportedWithoutMergingCommands()
    {
        using var result=Plotter1520.RenderEvents([Event(1,"M10,"),Event(2,"2\r"),Event(1,"D20,-20\r")],Options);
        Assert.Contains(result.Diagnostics,d=>d.Code=="1520_TRUNCATED");
        Assert.Equal("#008000",Assert.Single(Assert.Single(result.VectorPages).Strokes).Color);
    }
    [Fact]
    public void ResetStartsNewPageAndRestoresBlack()
    {
        using var result=Plotter1520.RenderEvents([Event(2,"3\r"),Event(1,"D10,-10\r"),Event(7,"\r"),Event(1,"D10,-10\r")],Options);
        Assert.Equal(2,result.Pages.Count);Assert.Equal("#cc0000",result.VectorPages[0].Strokes[0].Color);Assert.Equal("#000000",result.VectorPages[1].Strokes[0].Color);
    }
    [Fact]
    public void EmptyInputProducesNoPages()
    {
        using var result=Plotter1520.RenderEvents([],Options); Assert.Empty(result.Pages);Assert.Empty(result.VectorPages);
    }
    [Fact]
    public void ManualPositiveCoordinateBoxFitsOnVirtualPaper()
    {
        using var result=Plotter1520.RenderEvents([Event(1,"M 50 0\rD 50 150\rD 200 150\rD 200 0\rD 50 0\rH\r")],Options);
        var lines=Assert.Single(result.VectorPages).Strokes;
        Assert.Equal(4,lines.Count);
        Assert.All(lines,line=>Assert.True(line.Y1>=0 && line.Y2>=0));
        Assert.DoesNotContain(result.Diagnostics,d=>d.IsError);
    }
    [Fact]
    public void LongStrokeAppearsOnEveryIntersectedRollPage()
    {
        var options=Options with { Paper=PaperKind.Continuous, PageHeightMm=20 };
        using var result=Plotter1520.RenderEvents([Event(1,"M10;-10\rD10;-300\r")],options);
        Assert.Equal(4,result.Pages.Count);
        Assert.All(result.VectorPages,page=>Assert.Single(page.Strokes));
    }
    [Fact]
    public void InvalidJsonReportsAnInputError()
    {
        using var stream=new MemoryStream("{\"events\":[{}]}"u8.ToArray());
        Assert.Throws<InvalidDataException>(()=>Plotter1520.RenderJson(stream,Options));
    }
}
