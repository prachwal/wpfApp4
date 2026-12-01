using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;
public class Fx100Tests
{
    [Fact]
    public void WideModelPrintsBeyondFx80WidthWithoutWrapping()
    {
        using var result=PrinterInterpreter.Render(new MemoryStream(Enumerable.Repeat((byte)'A',100).ToArray()),new(PrinterKind.Fx100,PaperKind.Fanfold,Dpi:72));
        var page=Assert.Single(result.Pages);
        int maxX=0,maxY=0;
        for(int y=0;y<page.Height;y++)for(int x=0;x<page.Width;x++)if(page.GetPixel(x,y).Red<128){maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);}
        Assert.True(maxX>600);Assert.True(maxY<30);Assert.Equal("Fx100",result.Printer);
        Assert.Equal(1080,page.Width);
    }
    [Fact]
    public void RightMarginAccepts136PicaColumns()
    {
        using var result=PrinterInterpreter.Render(new MemoryStream([27,(byte)'Q',136,65]),new(PrinterKind.Fx100,PaperKind.Fanfold,Dpi:72));
        Assert.DoesNotContain(result.Diagnostics,d=>d.IsError);Assert.Single(result.Pages);
    }
    [Fact]
    public void SingleDensityGraphicsUsesFull816ColumnWidth()
    {
        byte[] job=[27,(byte)'K',48,3,..Enumerable.Repeat((byte)128,816)];
        using var result=PrinterInterpreter.Render(new MemoryStream(job),new(PrinterKind.Fx100,PaperKind.Fanfold,Dpi:72));
        var page=Assert.Single(result.Pages);
        bool farRight=false;
        for(int y=0;y<30;y++)for(int x=900;x<page.Width;x++)if(page.GetPixel(x,y).Red<128)farRight=true;
        Assert.True(farRight);Assert.DoesNotContain(result.Diagnostics,d=>d.IsError);
    }
    [Theory]
    [InlineData('i')]
    [InlineData('j')]
    public void Fx80OnlyCommandsAreNotAppliedToFx100(char command)
    {
        using var result=PrinterInterpreter.Render(new MemoryStream([27,(byte)command,1,65]),new(PrinterKind.Fx100,PaperKind.Fanfold,Dpi:72));
        Assert.Contains(result.Diagnostics,d=>d.Code=="FX100_UNSUPPORTED_COMMAND");
        Assert.Single(result.Pages);
    }
}
