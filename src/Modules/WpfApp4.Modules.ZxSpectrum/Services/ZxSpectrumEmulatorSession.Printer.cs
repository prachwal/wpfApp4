using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Services;

namespace WpfApp4.Modules.ZxSpectrum.Services;

public sealed partial class ZxSpectrumEmulatorSession
{
    private bool _isZxPrinterAttached;
    private ZxPrinter? _zxPrinter;

    public bool ModelSupportsZxPrinter => SelectedModel.Id is "zx16" or "zx48" or "zxplus";

    public bool IsZxPrinterAttached
    {
        get { lock (_sync) return _isZxPrinterAttached; }
        set
        {
            lock (_sync)
            {
                _isZxPrinterAttached = value;
                ApplyZxPrinterUnsafe();
            }
        }
    }

    public PrinterStatus? PrinterStatus
    {
        get
        {
            lock (_sync)
                return _isZxPrinterAttached && ModelSupportsZxPrinter && _zxPrinter is { } printer
                    ? new PrinterStatus("zxprinter", "Sinclair ZX Printer", null, printer.DotCount, printer.Overflowed, "dots")
                    : null;
        }
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        IReadOnlyList<byte[]> rows;
        lock (_sync) rows = _isZxPrinterAttached && ModelSupportsZxPrinter ? _zxPrinter?.GetRows() ?? [] : [];
        var pages = new List<PrintoutPage>();
        for (int first = 0; first < rows.Count; first += ZxPrinter.PageRows)
        {
            int height = Math.Min(ZxPrinter.PageRows, rows.Count - first);
            var bitmap = new PageBitmap(ZxPrinter.Width, height);
            byte paper = bitmap.ColorIndex("#DDDDCC");
            bitmap.FillRect(0, 0, ZxPrinter.Width, height, 1, paper);
            for (int y = 0; y < height; y++)
            {
                byte[] row = rows[first + y];
                for (int x = 0; x < ZxPrinter.Width; x++)
                {
                    if ((row[x >> 3] & (0x80 >> (x & 7))) != 0)
                        bitmap.FillRect(x, y, 1, 1, 1);
                }
            }

            pages.Add(new PrintoutPage(bitmap.Width, bitmap.Height, 71, bitmap.ToPng()));
        }

        return pages;
    }

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout()
    {
        lock (_sync) _zxPrinter?.Clear();
    }

    public byte[] RawPrintout()
    {
        lock (_sync) return _isZxPrinterAttached && ModelSupportsZxPrinter ? _zxPrinter?.RawPbm() ?? [] : [];
    }

    private void ApplyZxPrinterUnsafe()
    {
        ZxBus? bus = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? device) ? device as ZxBus : null;
        if (_isZxPrinterAttached && ModelSupportsZxPrinter)
        {
            _zxPrinter ??= new ZxPrinter();
            if (bus is not null) bus.ZxPrinter = _zxPrinter;
            if (_built?.Devices is Dictionary<string, IDevice> devices) devices["zxprinter"] = _zxPrinter;
        }
        else if (bus is not null)
        {
            bus.ZxPrinter = null;
            if (_built?.Devices is Dictionary<string, IDevice> devices) devices.Remove("zxprinter");
        }
    }
}
