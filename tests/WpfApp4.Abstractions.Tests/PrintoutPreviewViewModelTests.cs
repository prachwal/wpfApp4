using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PrintoutPreviewViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("preview").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class Loc : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class FakePrinter : IEmulatorPrinterController
    {
        public PrinterStatus? PrinterStatus { get; set; }

        public List<PrintoutPage> Pages { get; } = [];

        public byte[] Raw { get; set; } = [];

        public int Renders { get; private set; }

        public void Print(int bytes, int pages)
        {
            PrinterStatus = new PrinterStatus("mps801", "Commodore MPS-801", 4, bytes, false);
            Pages.Clear();
            for (int page = 0; page < pages; page++) Pages.Add(TestPrintouts.Page(72, [0, 1], [1, 0], [2, 2]));
        }

        public IReadOnlyList<string> SavePrintout(string filePath) => throw new NotSupportedException();

        public void ClearPrintout()
        {
            PrinterStatus = PrinterStatus is null ? null : PrinterStatus with { BytesReceived = 0 };
            Pages.Clear();
        }

        public IReadOnlyList<PrintoutPage> RenderPrintout()
        {
            Renders++;
            return [.. Pages];
        }

        public byte[] RawPrintout() => Raw;
    }

    private static PrintoutPreviewViewModel Create(FakePrinter printer, IPrintoutFullScreenService? fullScreen = null) => new(printer, new Loc(), fullScreen);

    [Fact]
    public async Task WithoutAPrinterNothingIsAvailableAndTheMonitorIsShown()
    {
        var vm = Create(new FakePrinter());

        await vm.RefreshAsync();

        Assert.False(vm.IsAvailable);
        Assert.True(vm.ShowMonitor);
        Assert.Empty(vm.Pages);
        Assert.False(PrintoutPreviewViewModel.Unavailable.IsAvailable);
    }

    [Fact]
    public async Task APrinterMakesTheTabAvailableButNothingIsRenderedUntilItIsShown()
    {
        var printer = new FakePrinter();
        printer.Print(10, pages: 2);
        var vm = Create(printer);

        await vm.RefreshAsync();

        Assert.True(vm.IsAvailable);
        Assert.True(vm.ShowMonitor);
        Assert.Equal(0, printer.Renders);

        vm.SelectPrintoutCommand.Execute(null);
        await vm.RefreshAsync();

        Assert.False(vm.ShowMonitor);
        Assert.Equal(1, printer.Renders);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(1, vm.PageNumber);
        Assert.Equal("Printout_PageText:1,2", vm.PageText);
        var decoded = Assert.IsAssignableFrom<BitmapSource>(vm.CurrentPage);
        Assert.Equal((2, 3), (decoded.PixelWidth, decoded.PixelHeight));
    }

    [Fact]
    public async Task ItRendersAgainOnlyWhenTheJobChanged()
    {
        var printer = new FakePrinter();
        printer.Print(10, pages: 1);
        var vm = Create(printer);
        vm.SelectPrintoutCommand.Execute(null);

        await vm.RefreshAsync();
        await vm.RefreshAsync();
        Assert.Equal(1, printer.Renders);

        printer.Print(25, pages: 2);
        await vm.RefreshAsync();

        Assert.Equal(2, printer.Renders);
        Assert.Equal(2, vm.PageCount);
    }

    [Fact]
    public async Task ANewSheetEmptiesThePreviewWithoutRendering()
    {
        var printer = new FakePrinter();
        printer.Print(10, pages: 2);
        var vm = Create(printer);
        vm.SelectPrintoutCommand.Execute(null);
        await vm.RefreshAsync();

        printer.ClearPrintout();
        await vm.RefreshAsync();

        Assert.Empty(vm.Pages);
        Assert.Equal(0, vm.PageNumber);
        Assert.Null(vm.CurrentPage);
        Assert.Equal(1, printer.Renders);
        Assert.True(vm.IsAvailable); // the printer is still there
    }

    [Fact]
    public async Task RemovingThePrinterBringsTheMonitorBack()
    {
        var printer = new FakePrinter();
        printer.Print(10, pages: 1);
        var vm = Create(printer);
        vm.SelectPrintoutCommand.Execute(null);
        await vm.RefreshAsync();

        printer.PrinterStatus = null;
        await vm.RefreshAsync();

        Assert.False(vm.IsAvailable);
        Assert.True(vm.ShowMonitor);
        Assert.False(vm.IsPrintoutTab);
        Assert.Empty(vm.Pages);
    }

    [Fact]
    public async Task PagesAreWalkedWithinTheirRange()
    {
        var printer = new FakePrinter();
        printer.Print(10, pages: 3);
        var vm = Create(printer);
        vm.SelectPrintoutCommand.Execute(null);
        await vm.RefreshAsync();

        Assert.False(vm.PreviousPageCommand.CanExecute(null));
        vm.NextPageCommand.Execute(null);
        vm.NextPageCommand.Execute(null);
        Assert.Equal(3, vm.PageNumber);
        Assert.False(vm.NextPageCommand.CanExecute(null));
        vm.PreviousPageCommand.Execute(null);
        Assert.Equal(2, vm.PageNumber);

        printer.Print(30, pages: 1); // a shorter job: the page number is pulled back in range
        await vm.RefreshAsync();
        Assert.Equal(1, vm.PageNumber);
    }

    [Fact]
    public void ZoomStartsOnTheWholePageAndStepsThroughFixedSizes()
    {
        var vm = Create(new FakePrinter());
        Assert.Equal(PrintoutZoomMode.FitPage, vm.ZoomMode);

        vm.ZoomInCommand.Execute(null);
        Assert.Equal((PrintoutZoomMode.Custom, 1.25), (vm.ZoomMode, vm.Zoom));
        Assert.Equal("125%", vm.ZoomText);
        vm.ZoomInCommand.Execute(null);
        Assert.Equal(1.5, vm.Zoom);
        vm.ZoomOutCommand.Execute(null);
        vm.ZoomOutCommand.Execute(null);
        vm.ZoomOutCommand.Execute(null);
        Assert.Equal(0.75, vm.Zoom);

        for (int i = 0; i < 20; i++) vm.ZoomOutCommand.Execute(null);
        Assert.Equal(0.25, vm.Zoom);
        for (int i = 0; i < 20; i++) vm.ZoomInCommand.Execute(null);
        Assert.Equal(4.0, vm.Zoom);

        vm.FitWidthCommand.Execute(null);
        Assert.Equal(PrintoutZoomMode.FitWidth, vm.ZoomMode);
        vm.ActualSizeCommand.Execute(null);
        Assert.Equal((PrintoutZoomMode.Custom, 1.0), (vm.ZoomMode, vm.Zoom));
        vm.FitPageCommand.Execute(null);
        Assert.Equal(PrintoutZoomMode.FitPage, vm.ZoomMode);
    }

    [Fact]
    public void ExportByExtension_PngPagesPdfOrTheRawBytes()
    {
        var printer = new FakePrinter { Raw = [1, 2, 3] };
        printer.Print(3, pages: 2);
        var vm = Create(printer);

        IReadOnlyList<string> png = vm.ExportTo(Path.Combine(_folder, "job.png"));
        Assert.Equal("Printout_Exported:2", vm.StatusText);
        IReadOnlyList<string> pdf = vm.ExportTo(Path.Combine(_folder, "job.pdf"));
        IReadOnlyList<string> raw = vm.ExportTo(Path.Combine(_folder, "job.prn"));

        Assert.Equal(["job-0001.png", "job-0002.png"], png.Select(Path.GetFileName));
        Assert.StartsWith("%PDF-1.4", File.ReadAllText(Assert.Single(pdf)));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Assert.Single(raw)));
    }

    [Fact]
    public void ExportingNothingWritesNothingAndSaysSo()
    {
        var vm = Create(new FakePrinter());

        Assert.Empty(vm.ExportTo(Path.Combine(_folder, "none.png")));

        Assert.Equal("Printout_Nothing", vm.StatusText);
        Assert.False(Directory.EnumerateFiles(_folder).Any());
    }

    [Fact]
    public void FullScreenIsOpenedAndClosedThroughTheService()
    {
        FakeFullScreenService fullScreen = new();
        var vm = Create(new FakePrinter(), fullScreen);

        vm.OpenFullScreenCommand.Execute(null);
        Assert.Same(vm, fullScreen.Opened);
        Assert.True(vm.IsFullScreen);
        Assert.False(vm.OpenFullScreenCommand.CanExecute(null)); // one window at a time

        vm.CloseFullScreenCommand.Execute(null);
        Assert.False(vm.IsFullScreen);
    }

    [Fact]
    public void WithoutAServiceFullScreenDoesNothing()
    {
        var vm = Create(new FakePrinter());

        vm.OpenFullScreenCommand.Execute(null);

        Assert.False(vm.IsFullScreen);
    }

    /// <summary>Stands in for the application's full screen window: it marks the preview as shown and closable.</summary>
    private sealed class FakeFullScreenService : IPrintoutFullScreenService
    {
        public PrintoutPreviewViewModel? Opened { get; private set; }

        public void Open(PrintoutPreviewViewModel preview)
        {
            Opened = preview;
            preview.IsFullScreen = true;
            preview.FullScreenCloser = () => preview.IsFullScreen = false;
        }
    }
}
