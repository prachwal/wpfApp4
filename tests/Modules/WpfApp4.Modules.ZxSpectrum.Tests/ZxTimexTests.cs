using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>
/// Timex TC2048 and TS2068. Source: Fuse 1.6.0 machines/tc2048.c, ts2068.c, tc2068.c, peripherals/scld.c,
/// display.c, joystick.c; timings from libspectrum 1.5.0 timings.c.
/// </summary>
public sealed class ZxTimexTests(ITestOutputHelper output)
{
    private static ZxSpectrumModel Model(string id) => ZxSpectrumModel.FindById(id)!;

    private static ZxBus Bus(string id)
    {
        ZxSpectrumModel model = Model(id);
        byte[] rom = new byte[model.RomSizeBytes];
        if (rom.Length > 0x4000) rom[0x4000] = 0xE8; // first byte of the 8 KB EXROM
        ZxUla ula = new(model.FrameTStates);
        return new ZxBus(model, new ZxMemory(model, rom), ula, new ZxKeyboard(ula), new ZxTapeDeck());
    }

    [Fact]
    public void Timings_AndMemorySizes_MatchTheMachines()
    {
        Assert.Equal((3_500_000L, 69_888, 16_384), (Model("tc2048").ClockHz, Model("tc2048").FrameTStates, Model("tc2048").RomSizeBytes));
        Assert.Equal((3_528_000L, 58_688, 24_576), (Model("ts2068").ClockHz, Model("ts2068").FrameTStates, Model("ts2068").RomSizeBytes));
        Assert.Null(Bus("tc2048").Ay);
        Assert.NotNull(Bus("ts2068").Ay);
        Assert.Equal(3, Bus("ts2068").Memory.RamBankCount);
    }

    [Theory]
    [InlineData("tc2048")]
    [InlineData("ts2068")]
    public void Ports_AreFullyDecoded_AndTheScldRegistersReadBack(string id)
    {
        ZxBus bus = Bus(id);

        bus.Out(0x00FE, 0x02);
        Assert.Equal(2, bus.Ula.BorderColor);
        bus.Out(0x00FC, 0x05); // even, but not $FE: a Sinclair ULA would answer, the Timex does not
        Assert.Equal(2, bus.Ula.BorderColor);

        bus.Out(0x12FF, 0x06);
        Assert.Equal(0x06, bus.In(0x00FF));
        bus.Out(0x00F4, 0x81);
        Assert.Equal(0x81, bus.In(0x34F4));
    }

    [Fact]
    public void Ts2068_HorizontalSelect_MapsEightKilobyteChunks_FromExromOrTheEmptyDock()
    {
        ZxBus bus = Bus("ts2068");
        bus.Write(0xE000, 0x42);

        bus.Out(0x00FF, 0x80); // bit 7: the selected chunks come from the EXROM
        bus.Out(0x00F4, 0x81); // chunks 0 and 7
        Assert.Equal(0xE8, bus.Read(0x0000));
        Assert.Equal(0xE8, bus.Read(0xE000)); // the same 8 KB appears in every chunk
        bus.Write(0xE000, 0x99); // ROM: ignored

        bus.Out(0x00FF, 0x00); // dock, with no cartridge in it
        Assert.Equal(0xFF, bus.Read(0xE000));

        bus.Out(0x00F4, 0x00);
        Assert.Equal(0x42, bus.Read(0xE000));
    }

    [Fact]
    public void Tc2048_HasNothingToPageIn()
    {
        ZxBus bus = Bus("tc2048");
        bus.Out(0x00FF, 0x80);
        bus.Out(0x00F4, 0x80);

        Assert.Equal(0xFF, bus.Read(0xE000));
    }

    [Fact]
    public void ScreenModes_UseTheSecondDisplayFile_ExtendedColour_AndHiRes()
    {
        ZxBus bus = Bus("tc2048");
        const int left = ZxUla.ActiveLeft;
        const int top = ZxUla.ActiveTop;
        uint[] pixels = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
        uint Pixel(int x, int y)
        {
            bus.RefreshFrame();
            _ = bus.CopyFrameTo(pixels);
            return pixels[((top + y) * ZxUla.FrameWidth) + left + x];
        }

        bus.Write(0x4000, 0x00);
        bus.Write(0x5800, 0x38); // black on white
        bus.Write(0x6000, 0xFF);
        bus.Write(0x7800, 0x0A); // red on blue

        Assert.Equal(ZxUla.PaletteBgra[7], Pixel(0, 0));

        bus.Out(0x00FF, 0x01); // second display file
        Assert.Equal(ZxUla.PaletteBgra[2], Pixel(0, 0));

        bus.Write(0x4000, 0x80);
        bus.Write(0x6000, 0x04); // attribute for pixel row 0 only
        bus.Write(0x6100, 0x05); // attribute for pixel row 1
        bus.Write(0x4100, 0x80);
        bus.Out(0x00FF, 0x02); // extended colour: one attribute per pixel row
        Assert.Equal((ZxUla.PaletteBgra[4], ZxUla.PaletteBgra[5]), (Pixel(0, 0), Pixel(0, 1)));

        // Hi-res: bytes alternate between the two files; colour 0 is bright black on bright white.
        bus.Write(0x4000, 0xFF);
        bus.Write(0x6000, 0x00);
        bus.Out(0x00FF, 0x06);
        Assert.Equal((ZxUla.PaletteBgra[8], ZxUla.PaletteBgra[15]), (Pixel(0, 0), Pixel(4, 0)));
        _ = Pixel(0, 0);
        Assert.Equal(ZxUla.PaletteBgra[15], pixels[0]); // the border takes the hi-res paper colour
    }

    [Fact]
    public void ScldBit6_DisablesTheFrameInterrupt()
    {
        ZxBus bus = Bus("tc2048");
        bus.Advance(Model("tc2048").FrameTStates);
        Assert.True(bus.Ula.InterruptActive);

        bus.Out(0x00FF, 0x40);
        bus.Advance(Model("tc2048").FrameTStates);

        Assert.False(bus.Ula.InterruptActive);
    }

    [Fact]
    public void Ts2068_ReadsBothJoysticksThroughAyRegister14()
    {
        ZxBus bus = Bus("ts2068");
        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        bus.SetJoystick(2, JoystickButtons.Right);

        bus.Out(0x00F5, 7);
        bus.Out(0x00F6, 0x40); // port A drives its register value
        bus.Out(0x00F5, 14);
        bus.Out(0x00F6, 0xFF);

        Assert.Equal(2, bus.JoystickPorts);
        Assert.Equal(0xFF, bus.In(0x00F6)); // no joystick selected by the address
        Assert.Equal(0xFF & ~0x81, bus.In(0x01F6));
        Assert.Equal(0xFF & ~0x08, bus.In(0x02F6));
        Assert.Equal(0xFF, bus.In(0x01F5));
        Assert.Equal(0xFF, bus.In(0x001F)); // there is no Kempston port

        bus.Out(0x00F5, 8);
        bus.Out(0x00F6, 0x0B);
        Assert.Equal(0x0B, bus.In(0x00F6));
    }

    [Fact]
    public void Tc2048_HasABuiltInKempstonThatCannotBeRemoved()
    {
        ZxBus bus = Bus("tc2048");
        bus.IsKempstonAttached = false;
        bus.SetJoystick(1, JoystickButtons.Fire);

        Assert.True(bus.IsKempstonAttached);
        Assert.Equal(0x10, bus.In(0x001F));
    }

    [Fact]
    public void ViewModel_ReportsThePortsAndExpansionsOfEachTimex()
    {
        ZxSpectrumEmulatorSession session = new();
        using ZxSpectrumViewModel vm = new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());

        Assert.True(vm.SelectProfile("ts2068"));
        Assert.Equal([1, 2], vm.JoystickPorts);
        Assert.Null(vm.JoystickUnavailableReason);
        Assert.False(vm.CanAttachKempston);
        Assert.False(vm.IsKempstonPlugged);
        Assert.False(vm.SetExpansionAttached("kempston", true));

        Assert.True(vm.SelectProfile("tc2048"));
        Assert.Equal([1], vm.JoystickPorts);
        Assert.Null(vm.JoystickUnavailableReason);
        Assert.False(vm.SetExpansionAttached("kempston", false));
        Assert.True(vm.IsKempstonPlugged);

        Assert.True(vm.SelectProfile("zx48"));
        Assert.True(vm.CanAttachKempston);
    }

    [ZxRomTheory("zx-spectrum-tc2048.rom", "zx-spectrum-ts2068.rom")]
    [InlineData("tc2048", "zx-spectrum-tc2048.rom", "1982 Sinclair Research Ltd")]
    [InlineData("ts2068", "zx-spectrum-ts2068.rom", "1983 Timex Computer Corp")]
    public void OriginalRom_BootsAndFindsAllItsRam(string id, string romName, string copyright)
    {
        string path = FindRom(romName)!;
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(path), id);

        spectrum.RunFrames(300);
        string screen = spectrum.ReadScreen();
        output.WriteLine(screen);

        Assert.Contains(copyright, screen.Replace('?', ' '), StringComparison.Ordinal);
        Assert.Equal(0xFFFF, spectrum.Bus.Read(0x5CB4) | (spectrum.Bus.Read(0x5CB5) << 8)); // P-RAMT
    }

    [ZxRomTheory("zx-spectrum.rom")]
    [InlineData(".sna")]
    [InlineData(".z80")]
    public void LoadingASpectrumSnapshot_OnTheTs2068_SwitchesToTheSpectrum48(string extension)
    {
        ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(Model("ts2068"));
        byte[] snapshot = extension == ".sna" ? new byte[ZxSaveState.Sna48Size] : new byte[30 + 49_152];
        if (extension == ".z80") snapshot[6] = 1;

        session.LoadStateFromBytes("game" + extension, snapshot);

        Assert.Equal("zx48", session.SelectedModel.Id);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(128)]
    public void Z80SnapshotsOfTimexMachines_AreRefused(byte mode)
    {
        byte[] header = new byte[87];
        header[30] = 55;
        header[34] = mode;

        Assert.Throws<NotSupportedException>(() => ZxSaveState.DetectZ80RequiredModel(header));
    }

    [Fact]
    public void SaveState_KeepsTheScldRegisters()
    {
        ZxBus bus = Bus("ts2068");
        bus.Out(0x00FF, 0x86);
        bus.Out(0x00F4, 0x80);
        ZxMemoryStateSnapshot memory = bus.Memory.CaptureState();
        ZxUlaStateSnapshot ula = bus.Ula.CaptureState();
        bus.Reset();
        Assert.Equal(0, bus.In(0x00FF));

        bus.Memory.RestoreState(memory);
        bus.Ula.RestoreState(ula);

        Assert.Equal(0x86, bus.In(0x00FF));
        Assert.Equal(0xE8, bus.Read(0xE000));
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
