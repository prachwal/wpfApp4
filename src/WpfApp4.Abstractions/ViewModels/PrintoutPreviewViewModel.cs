using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public enum PrintoutZoomMode
{
    FitPage,
    FitWidth,
    Custom,
}

/// <summary>
/// The printout of a machine's printer as a tab next to its monitor: the pages drawn so far, one at a time, with zoom,
/// export (PNG pages, PDF or the bytes the program sent) and a full screen window. The tab is there only while a printer is attached,
/// and the pages are drawn again only while it is shown and the job changed.
/// </summary>
public sealed partial class PrintoutPreviewViewModel : ObservableObject
{
    private static readonly double[] ZoomSteps = [0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0];

    private readonly IEmulatorPrinterController _source;
    private readonly ILocalizationService? _loc;
    private readonly IPrintoutFullScreenService? _fullScreen;
    private (string Profile, int Bytes, bool Overflowed)? _renderedJob;
    private int _ticket;
    private bool _rendering;
    private Task _renderTask = Task.CompletedTask;

    /// <summary>The printout of a machine's printer; the full screen window is opened through <paramref name="fullScreen"/> when given.</summary>
    public PrintoutPreviewViewModel(IEmulatorPrinterController source, ILocalizationService? localization, IPrintoutFullScreenService? fullScreen = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _loc = localization;
        _fullScreen = fullScreen;
    }

    /// <summary>For a machine without a printer: never available, so its monitor is always shown.</summary>
    public static PrintoutPreviewViewModel Unavailable { get; } = new(new NoPrinter(), null);

    public ILocalizationService? Loc => _loc;

    /// <summary>True while a printer is attached; the tab is shown only then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMonitor))]
    public partial bool IsAvailable { get; private set; }

    /// <summary>True while the printout tab is the selected one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMonitor))]
    [NotifyPropertyChangedFor(nameof(IsMonitorTab))]
    public partial bool IsPrintoutTab { get; private set; }

    public bool IsMonitorTab => !IsPrintoutTab;

    public bool ShowMonitor => !(IsAvailable && IsPrintoutTab);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageCount))]
    [NotifyPropertyChangedFor(nameof(HasPages))]
    public partial IReadOnlyList<ImageSource> Pages { get; private set; } = [];

    /// <summary>1-based number of the page shown; 0 when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    [NotifyPropertyChangedFor(nameof(PageText))]
    public partial int PageNumber { get; private set; }

    public int PageCount => Pages.Count;

    public bool HasPages => Pages.Count > 0;

    public ImageSource? CurrentPage => PageNumber is >= 1 && PageNumber <= Pages.Count ? Pages[PageNumber - 1] : null;

    public string PageText => Format("Printout_PageText", PageNumber, PageCount);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    public partial PrintoutZoomMode ZoomMode { get; private set; } = PrintoutZoomMode.FitPage;

    /// <summary>The factor of <see cref="PrintoutZoomMode.Custom"/>: 1 shows a page pixel for a pixel of the screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    public partial double Zoom { get; private set; } = 1.0;

    public string ZoomText => ZoomMode switch
    {
        PrintoutZoomMode.FitPage => Text("Printout_FitPage"),
        PrintoutZoomMode.FitWidth => Text("Printout_FitWidth"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{Zoom * 100:0}%"),
    };

    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFullScreenCommand))]
    public partial bool IsFullScreen { get; set; }

    /// <summary>Closes the full screen window; set by whoever opened it.</summary>
    public Action? FullScreenCloser { get; set; }

    [RelayCommand]
    private void SelectPrintout()
    {
        if (!IsPrintoutTab) IsPrintoutTab = true;
        Refresh();
    }

    [RelayCommand]
    private void SelectMonitor() => IsPrintoutTab = false;

    /// <summary>Called on every tick of the machine's view; cheap unless the job changed while the tab is shown.</summary>
    public void Refresh() => _ = RefreshAsync();

    public Task RefreshAsync()
    {
        PrinterStatus? status = _source.PrinterStatus;
        IsAvailable = status is not null;
        if (status is null)
        {
            IsPrintoutTab = false;
            _renderedJob = null;
            _ticket++;
            SetPages([]);
            return Task.CompletedTask;
        }

        if (!IsPrintoutTab && !IsFullScreen) return Task.CompletedTask;
        if (_rendering) return _renderTask; // wait for the one in flight; a job that changed meanwhile is drawn on the next tick
        (string, int, bool) job = (status.ProfileId, status.BytesReceived, status.Overflowed);
        if (job == _renderedJob) return Task.CompletedTask;
        if (status.BytesReceived == 0)
        {
            _renderedJob = job;
            _ticket++;
            SetPages([]);
            return Task.CompletedTask;
        }

        _renderTask = RenderAsync(job);
        return _renderTask;
    }

    private async Task RenderAsync((string, int, bool) job)
    {
        int ticket = ++_ticket;
        _rendering = true;
        try
        {
            IReadOnlyList<PrintoutPage> pages = await Task.Run(_source.RenderPrintout).ConfigureAwait(true);
            if (ticket != _ticket) return;
            SetPages([.. pages.Select(Decode)]);
            _renderedJob = job;
        }
        finally
        {
            _rendering = false;
        }
    }

    private static BitmapFrame Decode(PrintoutPage page)
    {
        using var stream = new MemoryStream(page.Png);
        BitmapFrame frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private void SetPages(IReadOnlyList<ImageSource> pages)
    {
        Pages = pages;
        PageNumber = pages.Count == 0 ? 0 : Math.Clamp(PageNumber, 1, pages.Count);
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousPage()
    {
        PageNumber--;
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private bool CanGoPrevious() => PageNumber > 1;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextPage()
    {
        PageNumber++;
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private bool CanGoNext() => PageNumber < Pages.Count;

    [RelayCommand]
    private void FitPage() => ZoomMode = PrintoutZoomMode.FitPage;

    [RelayCommand]
    private void FitWidth() => ZoomMode = PrintoutZoomMode.FitWidth;

    [RelayCommand]
    private void ActualSize() => SetZoom(1.0);

    [RelayCommand]
    private void ZoomIn() => SetZoom(ZoomSteps.FirstOrDefault(step => step > CurrentZoom, ZoomSteps[^1]));

    [RelayCommand]
    private void ZoomOut() => SetZoom(ZoomSteps.LastOrDefault(step => step < CurrentZoom, ZoomSteps[0]));

    /// <summary>The fit modes depend on the window, so stepping from one starts from 100 %.</summary>
    private double CurrentZoom => ZoomMode == PrintoutZoomMode.Custom ? Zoom : 1.0;

    private void SetZoom(double zoom)
    {
        Zoom = zoom;
        ZoomMode = PrintoutZoomMode.Custom;
    }

    [RelayCommand]
    private void Export()
    {
        SaveFileDialog dialog = new()
        {
            Title = Text("Printout_ExportTitle"),
            Filter = _loc?.Format("Printout_ExportFilter", _source.RawPrintoutExtension) ?? Text("Printout_ExportFilter"),
            DefaultExt = ".png",
            FileName = string.Create(CultureInfo.InvariantCulture, $"printout-{DateTime.Now:yyyyMMdd-HHmmss}.png"),
        };

        if (FileDialogs.Show(dialog)) _ = ExportTo(dialog.FileName);
    }

    /// <summary>Writes the whole printout: PNG pages for <c>.png</c>, a PDF for <c>.pdf</c>, anything else gets the bytes the program sent.</summary>
    public IReadOnlyList<string> ExportTo(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        try
        {
            IReadOnlyList<PrintoutPage> pages = _source.RenderPrintout();
            if (pages.Count == 0)
            {
                StatusText = Text("Printout_Nothing");
                return [];
            }

            string extension = Path.GetExtension(filePath);
            IReadOnlyList<string> files;
            if (string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                PrintoutExporter.SavePdf(pages, filePath);
                files = [filePath];
            }
            else if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase))
            {
                files = PrintoutExporter.SavePng(pages, filePath);
            }
            else
            {
                PrintoutExporter.SaveRaw(_source.RawPrintout(), filePath);
                files = [filePath];
            }

            StatusText = Format("Printout_Exported", files.Count);
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = Format("Printout_ExportFailed", ex.Message);
            return [];
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenFullScreen))]
    private void OpenFullScreen() => _fullScreen?.Open(this);

    private bool CanOpenFullScreen() => !IsFullScreen;

    [RelayCommand]
    private void CloseFullScreen() => FullScreenCloser?.Invoke();

    private string Text(string key) => _loc?.GetString(key) ?? key;

    private string Format(string key, params object[] args) => _loc?.Format(key, args) ?? string.Empty;

    private sealed class NoPrinter : IEmulatorPrinterController
    {
        public PrinterStatus? PrinterStatus => null;

        public IReadOnlyList<string> SavePrintout(string filePath) => [];

        public void ClearPrintout()
        {
        }

        public IReadOnlyList<PrintoutPage> RenderPrintout() => [];

        public byte[] RawPrintout() => [];
    }
}
