using System.IO;
using System.Text;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxPrinterTests
{
    private static ZxBus CreateBus()
    {
        ZxSpectrumModel model = ZxSpectrumModel.Spectrum48;
        ZxUla ula = new(model.FrameTStates);
        return new ZxBus(model, new ZxMemory(model, new byte[model.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
    }

    [Fact]
    public void Bus_PrinterPortReadsPresenceAndOnlySelectsWhenA2IsLow()
    {
        ZxBus bus = CreateBus();
        Assert.Equal(0xFF, bus.In(0x00FB));

        ZxPrinter printer = new();
        bus.ZxPrinter = printer;
        Assert.Equal(0x3E, bus.In(0x00FB)); // D6 low means connected.
        Assert.Equal(0xFF, bus.In(0x00FF)); // A2 high: printer does not drive the bus.

        bus.Out(0x00FF, 0x04); // A2 high must not stop the motor.
        bus.Out(0x00FB, 0x00);
        printer.Advance(210);
        bus.Out(0x00FB, 0x80);
        Assert.Equal(1, printer.DotCount);
    }

    [Fact]
    public void Printer_CapturesStylusDotsAndExportsRawPbm()
    {
        ZxPrinter printer = new();
        printer.TryWrite(0x00FB, 0x00); // motor on, fast speed
        printer.Advance(210);
        printer.TryWrite(0x00FB, 0x80); // powered stylus records the encoder dot
        printer.Advance(210);
        printer.TryWrite(0x00FB, 0x00); // unpowered stylus advances without marking

        Assert.Equal(2, printer.DotCount);
        Assert.Equal(new byte[] { 0x80 }, Assert.Single(printer.GetRows()).Take(1).ToArray());
        byte[] expected = Encoding.ASCII.GetBytes("P4\n256 1\n").Concat(new byte[32]).ToArray();
        expected[expected.Length - 32] = 0x80;
        Assert.Equal(expected, printer.RawPbm());
    }

    [Fact]
    public void Printer_ResetDropsPartialRowAndStopsMotor_ButClearAlsoRemovesPaper()
    {
        ZxPrinter printer = new();
        printer.TryWrite(0x00FB, 0x00);
        printer.Advance(210);
        printer.TryWrite(0x00FB, 0x80);
        printer.Reset();

        Assert.Equal(0, printer.DotCount);
        Assert.False(printer.TryRead(0x00FC, out _));
        Assert.True(printer.TryRead(0x00FB, out byte status));
        Assert.Equal(0x3E, status);
    }

    [Fact]
    public void ViewModel_ExposesOptionalPrinterAndKeepsAttachmentAcrossModelRebuild()
    {
        ZxSpectrumEmulatorSession session = new();
        using ZxSpectrumViewModel vm = new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());

        Assert.True(vm.CanAttachZxPrinter);
        vm.IsZxPrinterAttached = true;
        Assert.Contains(vm.Expansions, static expansion => expansion.Id == "zxprinter");
        Assert.Contains("zxprinter", vm.CopyExpansionIds);
        Assert.Equal("zxprinter", vm.PrinterStatus?.ProfileId);

        vm.SelectedModel = ZxSpectrumModel.Spectrum128;
        Assert.False(vm.CanAttachZxPrinter);
        Assert.Null(vm.PrinterStatus);

        vm.SelectedModel = ZxSpectrumModel.Spectrum48;
        Assert.True(vm.IsZxPrinterAttached);
        Assert.Equal("zxprinter", vm.PrinterStatus?.ProfileId);
    }

    [ZxRomFact("zx-spectrum.rom")]
    public void Original48KRom_LprintSendsTheTypedLineToThePrinterPort()
    {
        string romPath = FindRom("zx-spectrum.rom");
        byte[] rom = File.ReadAllBytes(romPath);
        ZxInterface1Tests.Spectrum spectrum = new(rom);
        ZxPrinter printer = new();
        spectrum.Bus.ZxPrinter = printer;
        spectrum.Reset();
        spectrum.RunFrames(250);

        spectrum.Chord("CAPS", "SYMBOL"); // extended mode, then C enters the LPRINT token
        spectrum.Chord("C");
        spectrum.Bus.Keyboard.TypeAscii(" \"HI\"\r");
        int frames = 0;
        while (frames < 600 && printer.DotCount < 2048)
        {
            spectrum.RunFrames(1);
            frames++;
        }

        Assert.False(spectrum.Bus.Keyboard.IsTyping);
        Assert.True(printer.DotCount == 2048, $"Captured {printer.DotCount} dots in {frames} frames.\n{spectrum.ReadScreen()}");
        IReadOnlyList<byte[]> rows = printer.GetRows();
        Assert.Equal(8, rows.Count);
        for (int row = 0; row < 8; row++)
        {
            Assert.Equal(rom[0x3D00 + (('H' - 32) * 8) + row], rows[row][0]);
            Assert.Equal(rom[0x3D00 + (('I' - 32) * 8) + row], rows[row][1]);
        }
    }

    [ZxRomFact("zx-spectrum.rom")]
    public void Original48KRom_CopyPrintsAll176ScreenRasterLines()
    {
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(FindRom("zx-spectrum.rom")));
        ZxPrinter printer = new();
        spectrum.Bus.ZxPrinter = printer;
        spectrum.Reset();
        spectrum.RunFrames(250);
        spectrum.Bus.Memory.Write(0x4000, 0x80); // One black pixel in the first raster line.

        spectrum.Chord("Z"); // COPY token in the initial K mode
        spectrum.Chord("ENTER");
        int frames = 0;
        while (frames < 600 && printer.RowCount < 176)
        {
            spectrum.RunFrames(1);
            frames++;
        }

        Assert.Equal(176, printer.RowCount);
        spectrum.RunFrames(20);
        Assert.InRange(printer.DotCount, 176 * ZxPrinter.Width, (177 * ZxPrinter.Width) - 1);
        Assert.Contains(printer.GetRows().Take(176), static row => row.Any(static value => value != 0));
    }

    private static string FindRom(string romName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "roms", "zxspectrum", romName);
            if (File.Exists(path)) return path;
        }

        throw new FileNotFoundException($"Local ROM required: roms/zxspectrum/{romName}");
    }
}
