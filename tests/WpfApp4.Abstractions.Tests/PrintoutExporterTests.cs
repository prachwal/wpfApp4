using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PrintoutExporterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("printout").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static PrintoutPage Page(int dpi, params byte[][] rows) => TestPrintouts.Page(dpi, rows);

    private static string Pdf(IReadOnlyList<PrintoutPage> pages)
    {
        using var output = new MemoryStream();
        PrintoutExporter.WritePdf(pages, output);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    [Fact]
    public void SavePng_WritesOneNumberedFilePerPage()
    {
        PrintoutPage[] pages = [Page(72, [0, 1], [1, 0]), Page(72, [1, 1], [0, 0])];

        IReadOnlyList<string> files = PrintoutExporter.SavePng(pages, Path.Combine(_folder, "sub", "job.png"));

        Assert.Equal(["job-0001.png", "job-0002.png"], files.Select(Path.GetFileName));
        Assert.Equal(pages[1].Png, File.ReadAllBytes(files[1]));
    }

    [Fact]
    public void SavePng_WithoutPagesWritesNothing()
    {
        Assert.Empty(PrintoutExporter.SavePng([], Path.Combine(_folder, "none.png")));
        Assert.False(Directory.EnumerateFiles(_folder).Any());
    }

    [Fact]
    public void SaveRaw_WritesTheBytes()
    {
        string file = Path.Combine(_folder, "job.prn");

        PrintoutExporter.SaveRaw([1, 2, 3], file);

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(file));
    }

    [Fact]
    public void Pdf_HasOnePageEachWithItsSizeInPoints()
    {
        PrintoutPage[] pages = [Page(72, [0, 1, 2], [1, 0, 2]), Page(144, [2, 2], [0, 1])];

        string text = Pdf(pages);

        Assert.StartsWith("%PDF-1.4", text, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
        Assert.Contains("/Count 2", text, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(text, @"/Type /Page\b(?!s)"));
        Assert.Contains("/MediaBox [0 0 3 2]", text, StringComparison.Ordinal); // 3 x 2 pixels at 72 dpi
        Assert.Contains("/MediaBox [0 0 1 1]", text, StringComparison.Ordinal); // 2 x 2 pixels at 144 dpi
    }

    [Fact]
    public void Pdf_CrossReferenceTablePointsAtEveryObject()
    {
        PrintoutPage[] pages = [Page(72, [0, 1], [1, 0]), Page(72, [1, 1], [0, 0])];
        string text = Pdf(pages);

        int start = int.Parse(Regex.Match(text, @"startxref\n(\d+)\n").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n", text[start..], StringComparison.Ordinal);
        MatchCollection entries = Regex.Matches(text[start..], @"(\d{10}) 00000 n \n");
        Assert.Equal(2 + (3 * pages.Length), entries.Count); // catalog, page tree, then page, contents and image per page
        for (int index = 0; index < entries.Count; index++)
        {
            int offset = int.Parse(entries[index].Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.StartsWith($"{index + 1} 0 obj", text[offset..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Pdf_EmbedsThePixelsAsAnIndexedFlateImage()
    {
        string text = Pdf([Page(72, [0, 1, 2], [1, 0, 2])]);

        Assert.Contains("/ColorSpace [/Indexed /DeviceRGB 2 <FFFFFF000000CC0000>]", text, StringComparison.Ordinal);
        Assert.Contains("/Predictor 15 /Colors 1 /BitsPerComponent 8 /Columns 3", text, StringComparison.Ordinal);
        int image = text.IndexOf("/Subtype /Image", StringComparison.Ordinal);
        int from = text.IndexOf("stream\n", image, StringComparison.Ordinal) + "stream\n".Length;
        int to = text.IndexOf("\nendstream", from, StringComparison.Ordinal);
        using var inflated = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(text[from..to])), CompressionMode.Decompress);
        using var rows = new MemoryStream();
        inflated.CopyTo(rows);
        Assert.Equal(new byte[] { 0, 0, 1, 2, 0, 1, 0, 2 }, rows.ToArray()); // a filter byte and the indices of each row
    }

    [Fact]
    public void Pdf_RefusesWhatIsNotAnIndexedPng()
    {
        using var output = new MemoryStream();

        Assert.Throws<InvalidDataException>(() => PrintoutExporter.WritePdf([new PrintoutPage(1, 1, 72, [1, 2, 3])], output));
    }
}
