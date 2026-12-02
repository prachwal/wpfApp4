using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PrinterPanelViewModelTests
{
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

    private sealed class Printer : IEmulatorPrinterController, IEmulatorPrinterNotifications
    {
        public PrinterStatus? PrinterStatus { get; set; }
        public event EventHandler? PrinterChanged;
        public string? SavedPath { get; private set; }
        public IReadOnlyList<string> SavePrintout(string filePath)
        {
            SavedPath = filePath;
            File.WriteAllText(filePath, "test");
            return [filePath];
        }
        public void ClearPrintout()
        {
            if (PrinterStatus is { } status) PrinterStatus = status with { BytesReceived = 0 };
            PrinterChanged?.Invoke(this, EventArgs.Empty);
        }
        public IReadOnlyList<PrintoutPage> RenderPrintout() => [];
        public byte[] RawPrintout() => [];
        public void SetStatus(PrinterStatus? status)
        {
            PrinterStatus = status;
            PrinterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static PrinterPanelViewModel Create(Printer printer, Func<string?, bool>? select = null) => new(
        printer,
        new Loc(),
        [new PrinterPanelChoice("fx80", "Epson FX-80"), new PrinterPanelChoice("fx100", "Epson FX-100")],
        select,
        "EmulatorPrinter",
        "c64");

    [Fact]
    public void SelectionRefreshesStatusAndNotifiesFromThePrinter()
    {
        var source = new Printer();
        using var panel = Create(source, id =>
        {
            source.SetStatus(id is null or "" ? null : new PrinterStatus(id, "Epson " + id, 4, 12, false));
            return true;
        });

        panel.PrinterId = "fx80";

        Assert.Equal("fx80", panel.PrinterId);
        Assert.True(panel.IsAvailable);
        Assert.Equal("Emulator_PrinterStatus:4,12", panel.PrinterStatusText);
        Assert.Equal("EmulatorPrinterComboBox", panel.ComboBoxAutomationId);
        panel.PrinterId = string.Empty;
        Assert.False(panel.IsAvailable);
    }

    [Fact]
    public void NewSheetClearsAndRefreshesTheStatus()
    {
        var source = new Printer { PrinterStatus = new PrinterStatus("fx80", "FX-80", null, 9, false) };
        using var panel = Create(source);

        panel.NewSheetCommand.Execute(null);

        Assert.Equal(0, panel.PrinterStatus?.BytesReceived);
        Assert.Equal("Emulator_PrinterStatusGeneric:0,Emulator_PrinterUnitBytes", panel.PrinterStatusText);
    }

    [Fact]
    public void SaveCommandWritesToTheAnsweredTemporaryPath()
    {
        string directory = Directory.CreateTempSubdirectory("printer-panel").FullName;
        string path = Path.Combine(directory, "job.png");
        try
        {
            var source = new Printer { PrinterStatus = new PrinterStatus("fx80", "FX-80", null, 4, false) };
            using var panel = Create(source);
            FileDialogs.AnswerNext(path);

            panel.SavePrintoutAsCommand.Execute(null);

            Assert.Equal(path, source.SavedPath);
            Assert.True(File.Exists(path));
            Assert.Equal("Emulator_PrinterSavedFormat:1", panel.StatusMessage);
        }
        finally
        {
            FileDialogs.Clear();
            Directory.Delete(directory, recursive: true);
        }
    }
}
