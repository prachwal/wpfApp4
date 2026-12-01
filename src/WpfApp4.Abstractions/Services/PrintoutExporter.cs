using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Services;

/// <summary>Writes a printout to disk: PNG pages, a PDF with one page per sheet, or the bytes the printer received.</summary>
public static class PrintoutExporter
{
    /// <summary>One PNG per page next to <paramref name="filePath"/>: <c>name-0001.png</c>, <c>name-0002.png</c>... Existing files are replaced; nothing is written for no pages.</summary>
    public static IReadOnlyList<string> SavePng(IReadOnlyList<PrintoutPage> pages, string filePath)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (pages.Count == 0) return [];
        string full = Path.GetFullPath(filePath);
        string directory = Path.GetDirectoryName(full)!;
        string stem = Path.GetFileNameWithoutExtension(full);
        Directory.CreateDirectory(directory);
        var files = new List<string>();
        for (int index = 0; index < pages.Count; index++)
        {
            string file = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{stem}-{index + 1:D4}.png"));
            File.WriteAllBytes(file, pages[index].Png);
            files.Add(file);
        }

        return files;
    }

    public static void SaveRaw(byte[] data, string filePath)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        File.WriteAllBytes(filePath, data);
    }

    public static void SavePdf(IReadOnlyList<PrintoutPage> pages, string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        using FileStream stream = new(filePath, FileMode.Create, FileAccess.Write);
        WritePdf(pages, stream);
    }

    /// <summary>
    /// A PDF 1.4 with a page for each printout page, sized in points from the pixels and the dpi. The PNG's compressed pixels are
    /// embedded as they are (Flate with the PNG predictor) in an indexed colour space, so the file stays about as small as the PNGs.
    /// </summary>
    public static void WritePdf(IReadOnlyList<PrintoutPage> pages, Stream output)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(output);
        using var body = new MemoryStream();
        var offsets = new List<int>();

        void Begin(int number)
        {
            while (offsets.Count < number) offsets.Add(0);
            offsets[number - 1] = (int)body.Length;
            Write(body, $"{number} 0 obj\n");
        }

        Write(body, "%PDF-1.4\n");
        Begin(1);
        Write(body, "<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        Write(body, $"<< /Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, pages.Count).Select(index => $"{3 + (3 * index)} 0 R"))}] /Count {pages.Count} >>\nendobj\n");
        for (int index = 0; index < pages.Count; index++)
        {
            PrintoutPage page = pages[index];
            (byte[] palette, byte[] pixels) = ReadIndexedPng(page.Png);
            string width = Points(page.Width, page.Dpi);
            string height = Points(page.Height, page.Dpi);
            int pageObject = 3 + (3 * index), contents = pageObject + 1, image = pageObject + 2;
            Begin(pageObject);
            Write(body, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /XObject << /Im0 {image} 0 R >> >> /Contents {contents} 0 R >>\nendobj\n");
            string drawing = $"q {width} 0 0 {height} 0 0 cm /Im0 Do Q";
            Begin(contents);
            Write(body, $"<< /Length {drawing.Length} >>\nstream\n{drawing}\nendstream\nendobj\n");
            Begin(image);
            Write(body, $"<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} /ColorSpace [/Indexed /DeviceRGB {(palette.Length / 3) - 1} <{Convert.ToHexString(palette)}>] " +
                $"/BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 1 /BitsPerComponent 8 /Columns {page.Width} >> /Length {pixels.Length} >>\nstream\n");
            body.Write(pixels);
            Write(body, "\nendstream\nendobj\n");
        }

        int xref = (int)body.Length;
        Write(body, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) Write(body, string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n"));
        Write(body, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        body.Position = 0;
        body.CopyTo(output);
    }

    /// <summary>Size in points (1/72 inch) without trailing zeros.</summary>
    private static string Points(int pixels, int dpi) =>
        (pixels * 72.0 / dpi).ToString("0.####", CultureInfo.InvariantCulture);

    private static void Write(Stream stream, string text) => stream.Write(Encoding.Latin1.GetBytes(text));

    /// <summary>The palette and the zlib-compressed rows of an 8-bit palette PNG, as the PNG writer of the printers makes it.</summary>
    private static (byte[] Palette, byte[] Pixels) ReadIndexedPng(byte[] png)
    {
        byte[] signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(signature)) throw new InvalidDataException("Not a PNG file.");
        byte[]? palette = null;
        bool indexed = false;
        using var pixels = new MemoryStream();
        int at = 8;
        while (at + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = Encoding.ASCII.GetString(png, at + 4, 4);
            if (length < 0 || at + 12 + length > png.Length) throw new InvalidDataException("A PNG chunk runs past the end of the file.");
            ReadOnlySpan<byte> data = png.AsSpan(at + 8, length);
            switch (type)
            {
                case "IHDR":
                    indexed = length == 13 && data[8] == 8 && data[9] == 3;
                    break;
                case "PLTE":
                    palette = data.ToArray();
                    break;
                case "IDAT":
                    pixels.Write(data);
                    break;
            }

            at += 12 + length;
        }

        if (!indexed || palette is null || palette.Length == 0 || pixels.Length == 0) throw new InvalidDataException("The page is not an 8-bit palette PNG.");
        return (palette, pixels.ToArray());
    }
}
