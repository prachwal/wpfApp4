using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Printers;

public static class PrintoutPages
{
    /// <summary>The pages of a render as PNG files, for a preview or an export.</summary>
    public static IReadOnlyList<PrintoutPage> From(RenderResult result, int dpi)
    {
        ArgumentNullException.ThrowIfNull(result);
        return [.. result.Pages.Select(page => new PrintoutPage(page.Width, page.Height, dpi, page.ToPng()))];
    }
}
