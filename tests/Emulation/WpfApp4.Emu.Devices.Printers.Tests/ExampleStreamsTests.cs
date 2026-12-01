namespace WpfApp4.Emu.Devices.Printers.Tests;

/// <summary>
/// Authored byte streams from c64print for exercising each profile. They are synthetic, not captures from VICE or a printer, so
/// they show only that every profile takes a plausible job and draws something without errors (see docs/emulation/printers.md).
/// </summary>
public sealed class ExampleStreamsTests
{
    public static TheoryData<string, PrinterKind, int> Streams => new()
    {
        { "mps801-text.prn", PrinterKind.Mps801, 7 },
        { "mps801-bit-image.prn", PrinterKind.Mps801, 0 },
        { "mps803-demo.prn", PrinterKind.Mps803, 0 },
        { "nl10-cbm-demo.prn", PrinterKind.StarNl10, 7 },
        { "nl10-ascii-demo.prn", PrinterKind.StarNl10, 0 },
        { "fx80-text.prn", PrinterKind.Fx80, 0 },
        { "fx80-graphics.prn", PrinterKind.Fx80, 0 },
        { "fx100-wide.prn", PrinterKind.Fx100, 0 },
        { "1520-plot.prn", PrinterKind.Commodore1520, 1 },
    };

    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Examples", name);

    [Theory]
    [MemberData(nameof(Streams))]
    public void EveryExampleDrawsSomethingWithoutErrors(string file, PrinterKind kind, int secondary)
    {
        using var stream = File.OpenRead(Path(file));
        var options = new RenderOptions(kind, kind == PrinterKind.Fx100 ? PaperKind.Fanfold : PaperKind.A4, Dpi: 72,
            SecondaryAddress: secondary, Nl10Mode: file.Contains("ascii", StringComparison.Ordinal) ? Nl10CharacterMode.Ascii : Nl10CharacterMode.Cbm);

        using var result = PrinterInterpreter.Render(stream, options);

        Assert.NotEmpty(result.Pages);
        Assert.True(result.Pages[0].HasInk, file);
        // Warnings about approximated glyphs are expected; an error means the parser could not follow the stream.
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.IsError);
    }

    [Fact]
    public void ThePlotterColourExampleKeepsItsPens()
    {
        using var stream = File.OpenRead(Path("1520-color.events.json"));

        using var result = Plotter1520.RenderJson(stream, new RenderOptions(PrinterKind.Commodore1520, Dpi: 72));

        Assert.NotEmpty(result.Pages);
        Assert.True(result.VectorPages.SelectMany(page => page.Strokes).Select(stroke => stroke.Color).Distinct().Count() > 1);
    }
}
