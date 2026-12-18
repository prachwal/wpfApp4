using System.IO;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>
/// The 16K and +2A variants. Source: Fuse 1.6.0 machines/spec16.c (empty memory reads $FF and ignores writes)
/// and machines/specplus2a.c (the +3 ROMs and $1FFD paging, but no uPD765).
/// </summary>
public sealed class ZxModelVariantTests(ITestOutputHelper output)
{
    private static ZxSpectrumModel Model(string id) => ZxSpectrumModel.FindById(id)!;

    private static ZxBus Bus(string id)
    {
        ZxSpectrumModel model = Model(id);
        ZxUla ula = new(model.FrameTStates);
        return new ZxBus(model, new ZxMemory(model, new byte[model.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
    }

    [Fact]
    public void Spectrum16K_HasNothingAbove7FFF()
    {
        ZxBus bus = Bus("zx16");

        bus.Write(0x7FFF, 0x12);
        bus.Write(0x8000, 0x34);
        bus.Write(0xFFFF, 0x56);

        Assert.Equal(0x12, bus.Read(0x7FFF));
        Assert.Equal(0xFF, bus.Read(0x8000));
        Assert.Equal(0xFF, bus.Read(0xFFFF));
        Assert.Equal(1, bus.Memory.RamBankCount);
        Assert.Null(bus.Ay);
        Assert.True(bus.SupportsMelodik); // Fuse offers it on every 48K-class machine, including the 16K
    }

    [Fact]
    public void Plus2A_HasPlus3Paging_ButNoFloppyController()
    {
        ZxBus bus = Bus("zxplus2a");

        Assert.Null(bus.Fdc);
        Assert.NotNull(bus.Ay);
        Assert.Equal(0xFF, bus.In(0x2FFD));
        Assert.Equal(0xFF, bus.In(0x3FFD));

        bus.Out(0x1FFD, 0x01); // special all-RAM mode, banks 0-3
        Assert.True(bus.Memory.SpecialMode);
        bus.Write(0x0000, 0x5A);
        Assert.Equal(0x5A, bus.Read(0x0000));
    }

    [ZxRomFact("zx-spectrum-plus2.rom")]
    public void Plus2Rom_BootsToMenu_AndStarts128Basic()
    {
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(FindRom("zx-spectrum-plus2.rom")!), "zxplus2", fontOffset: 0x4000 + 0x3D00);
        spectrum.RunFrames(300);
        string menu = spectrum.ReadScreen();
        output.WriteLine(menu);
        Assert.Contains("128 BASIC", menu, StringComparison.Ordinal);
        spectrum.Chord("CAPS", "6"); // select 128 BASIC
        spectrum.Chord("ENTER");
        spectrum.RunFrames(100);
        string basic = spectrum.ReadScreen();
        Assert.Contains("128 BASIC", basic, StringComparison.Ordinal);
        Assert.DoesNotContain("Tape Loader", basic, StringComparison.Ordinal);
    }

    [ZxRomTheory("zx-spectrum.rom")]
    [InlineData("zx16", "zx-spectrum.rom", 0x7FFF)]
    [InlineData("zx48", "zx-spectrum.rom", 0xFFFF)]
    [InlineData("zxplus", "zx-spectrum.rom", 0xFFFF)]
    public void OriginalRom_MeasuresTheInstalledMemory(string modelId, string romName, int expectedRamTop)
    {
        string path = FindRom(romName)!;
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(path), modelId);

        spectrum.RunFrames(150);

        // P-RAMT ($5CB4): the last byte of RAM the ROM found at start-up.
        Assert.Equal(expectedRamTop, spectrum.Bus.Read(0x5CB4) | (spectrum.Bus.Read(0x5CB5) << 8));
        Assert.Contains("1982 Sinclair Research Ltd", spectrum.ReadScreen().Replace('?', ' '), StringComparison.Ordinal);
    }

    [ZxRomTheory("zx-spectrum-plus3.rom")]
    [InlineData("zxplus2a", "Drive M: available", "Drives A:")]
    [InlineData("zxplus3", "Drives A: and M: available", "Drive M:")]
    public void Plus3Rom_FindsOutWhetherThereIsADiskDrive(string modelId, string expected, string notExpected)
    {
        string path = FindRom("zx-spectrum-plus3.rom")!;
        // The menu uses the character set of ROM 3 (48 BASIC).
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(path), modelId, fontOffset: 0xC000 + 0x3D00);

        spectrum.RunFrames(300);
        string screen = spectrum.ReadScreen();
        output.WriteLine(screen);

        Assert.Contains(expected, screen, StringComparison.Ordinal);
        Assert.DoesNotContain(notExpected, screen, StringComparison.Ordinal);
    }

    [Fact]
    public void NewModels_AreOfferedWithTheirRoms()
    {
        Assert.Equal(["zx48", "zx16", "zxplus", "zx128", "zxplus2", "zxplus2a", "zxplus3", "pentagon128", "tc2048", "ts2068"], ZxSpectrumModel.All.Select(m => m.Id));
        Assert.Equal("zx-spectrum.rom", Model("zxplus").RomFileName);
        Assert.Equal("zx-spectrum.rom", Model("zx16").RomFileName);
        Assert.Equal("zx-spectrum-plus3.rom", Model("zxplus2a").RomFileName);
        Assert.Equal(["zxplus3", "pentagon128"], ZxSpectrumModel.All.Where(m => m.HasFloppyDrive).Select(m => m.Id));
    }

    [ZxModelTheory("zx16")]
    [InlineData(".sna")]
    [InlineData(".z80")]
    public void LoadingA48KSnapshot_OnThe16K_SwitchesToThe48K(string extension)
    {
        ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(Model("zx16"));
        byte[] snapshot = extension == ".sna" ? new byte[ZxSaveState.Sna48Size] : Z80Version1();

        session.LoadStateFromBytes("game" + extension, snapshot);

        Assert.Equal("zx48", session.SelectedModel.Id);
    }

    [ZxModelFact("zx16")]
    public void SavingSna_On16K_WritesTheEmptyUpperMemoryAsFF()
    {
        ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(Model("zx16"));
        for (int i = 0; i < 150; i++) _ = session.StepAndPublishFrame();

        byte[] sna = session.SaveStateToBytes("game.sna");

        Assert.Equal(ZxSaveState.Sna48Size, sna.Length);
        Assert.All(sna.AsSpan(ZxSaveState.SnaHeaderSize + 0x4000).ToArray(), b => Assert.Equal(0xFF, b));
    }

    [Theory]
    [InlineData(7, "zxplus3")]
    [InlineData(9, "pentagon128")]
    [InlineData(12, "zxplus2")]
    [InlineData(13, "zxplus2a")]
    public void Z80HardwareMode_SelectsTheMatchingModel(byte mode, string expected)
    {
        byte[] header = new byte[87];
        header[30] = 55; // extended header length (version 3 with the $1FFD byte)
        header[34] = mode;

        Assert.Equal(expected, ZxSaveState.DetectZ80RequiredModel(header).Id);
    }

    private static byte[] Z80Version1()
    {
        byte[] data = new byte[30 + (3 * ZxMemory.BankSize)];
        data[6] = 0x01; // non-zero PC marks version 1
        return data;
    }

    private static string? FindRom(string name)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "roms", "zxspectrum", name);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
