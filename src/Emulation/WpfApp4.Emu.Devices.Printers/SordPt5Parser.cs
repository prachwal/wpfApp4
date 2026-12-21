namespace WpfApp4.Emu.Devices.Printers;

/// <summary>Preview of the text and ESC K columns emitted by BASIC-F.</summary>
internal static class SordPt5Parser
{
    public static RenderResult Render(Stream input, RenderOptions options)
    {
        var result = new RenderResult { Printer = options.Printer.ToString() };
        result.Diagnostics.Add(new(0, "PT5_PREVIEW",
            "BASIC-F stream preview using Epson ESC K column spacing and approximate text glyphs; physical PT-5 timing is not modeled."));
        using var page = new RasterPage(options);
        bool content = false;
        long offset = 0;
        void Error(long at, string message)
        {
            if (options.Strict) throw new InvalidDataException($"PT5 at byte offset {at}: {message}");
            result.Diagnostics.Add(new(at, "PT5_STREAM", message, true));
        }
        void CheckPage()
        {
            if (page.Y + 240 <= page.Height - 216) return;
            if (content) result.Pages.Add(page.Bitmap.Copy());
            page.Reset();
            content = false;
        }

        int value;
        while ((value = input.ReadByte()) >= 0)
        {
            long at = offset++;
            if (value == 13) { page.CarriageReturn(); continue; }
            if (value == 10) { page.LineFeed(carriageReturn: false); CheckPage(); continue; }
            if (value is >= 32 and <= 126)
            {
                CheckPage();
                page.Print((byte)value);
                content = true;
                continue;
            }
            if (value != 27) { Error(at, "Unsupported control byte."); break; }
            int command = input.ReadByte();
            int low = input.ReadByte();
            int high = input.ReadByte();
            offset += 3;
            if (command != 'K' || low < 0 || high < 0)
            {
                Error(at, "Expected a complete ESC K length.");
                break;
            }
            int count = low | (high << 8);
            for (int i = 0; i < count; i++)
            {
                int column = input.ReadByte();
                if (column < 0)
                {
                    Error(at, "Truncated ESC K graphics.");
                    goto Finished;
                }
                offset++;
                CheckPage();
                page.DotColumn((byte)column, msbTop: true, xPitch: 36, yPitch: 30, bits: 8);
                content = true;
            }
        }
    Finished:
        if (content) result.Pages.Add(page.Bitmap.Copy());
        return result;
    }
}
