using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class Mps801Tests
{
    private static RenderResult Render(byte[] bytes, int sa=0) => PrinterInterpreter.Render(new MemoryStream(bytes),new RenderOptions(PrinterKind.Mps801,Dpi:72,SecondaryAddress:sa));
    private static HashSet<(int X,int Y)> Ink(PageBitmap bitmap)
    {
        var result=new HashSet<(int,int)>();
        for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++){var c=bitmap.GetPixel(x,y);if(c.Red<128&&c.Green<128&&c.Blue<128)result.Add((x,y));}
        return result;
    }

    [Fact]
    public void BitImageExitIsRecognizedBeforeFollowingTextAndCarriageReturnFeeds()
    {
        using var result=Render([8,129,15,(byte)'A',13,(byte)'B']);
        var pixels=Ink(Assert.Single(result.Pages));
        Assert.NotEmpty(pixels);
        Assert.Contains(pixels,p=>p.Y>10);
    }

    [Fact]
    public void SecondaryAddressChangesUppercaseGraphicsCodeToBusinessLowercase()
    {
        using var graphics=Render([193],0);using var business=Render([193],7);
        var a=Ink(Assert.Single(graphics.Pages));var b=Ink(Assert.Single(business.Pages));
        Assert.NotEmpty(a);Assert.NotEmpty(b);Assert.NotEqual(a,b);
        Assert.Contains(graphics.Diagnostics,d=>d.Code=="MPS_GRAPHICS_APPROX");
    }

    [Fact]
    public void QuoteModeRendersVisibleReverseControlGlyph()
    {
        using var quoted=Render([34,1,34]);using var normal=Render([(byte)'?']);
        var a=Ink(Assert.Single(quoted.Pages));var b=Ink(Assert.Single(normal.Pages));
        Assert.NotEmpty(a);Assert.NotEmpty(b);Assert.NotEqual(a,b);
        Assert.Contains(quoted.Diagnostics,d=>d.Code=="MPS_QUOTED_CONTROL_APPROX");
    }

    [Fact]
    public void BusinessModeHasDistinctLowercaseGlyphs()
    {
        using var result=Render([(byte)'A',(byte)'a'],7);
        var pixels=Ink(Assert.Single(result.Pages));
        Assert.NotEmpty(pixels);
        // Both six-dot cells are occupied, with a distinct lower-case glyph pattern.
        var left=pixels.Where(p=>p.X<10).Select(p=>(p.X,p.Y)).ToHashSet();
        var right=pixels.Where(p=>p.X>=10&&p.X<20).Select(p=>(p.X-10,p.Y)).ToHashSet();
        Assert.NotEmpty(left);Assert.NotEmpty(right);Assert.NotEqual(left,right);
    }
}
