using System.IO;
using System.Text;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>COM1, the serial mouse, the LPT1 printer and the cassette deck in the PC module: expansions, conflicts and MCP entry points.</summary>
public sealed class PcPeripheralsModuleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-peripherals").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly PcEmulatorSession _session;
    private readonly PcViewModel _vm;

    public PcPeripheralsModuleTests()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        _session = new PcEmulatorSession(name => name == PcEmulatorSession.BiosFile ? bios : null);
        _vm = new PcViewModel(_session, _settings, new StubLocalizationService(), profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Com1_AttachesThroughTheExpansion_AndOpensTheSerialPanel()
    {
        Assert.False(_vm.HasCom1);
        Assert.False(_vm.Serial.IsSerialAvailable);

        Assert.True(_vm.SetExpansionAttached("com1", true));

        Assert.True(_vm.HasCom1);
        Assert.True(_vm.Serial.IsSerialAvailable);
    }

    [Fact]
    public void SerialMouse_IsRefusedWithoutCom1_AndWorksWithIt()
    {
        Assert.False(_vm.Expansions.Single(e => e.Id == "serial-mouse").IsAvailable);

        _ = _vm.SetExpansionAttached("serial-mouse", true);
        Assert.False(_vm.HasSerialMouse);
        Assert.False(_vm.SetMouse(3, 4, leftButton: false), "no mouse fitted: MCP set_mouse is refused");

        Assert.True(_vm.SetExpansionAttached("com1", true));
        Assert.True(_vm.SetExpansionAttached("serial-mouse", true));
        Assert.True(_vm.HasSerialMouse);
        Assert.True(_vm.SetMouse(3, 4, leftButton: true));
    }

    [Fact]
    public void RemovingCom1_AlsoRemovesTheMouseOnIt()
    {
        Assert.True(_vm.SetExpansionAttached("com1", true));
        Assert.True(_vm.SetExpansionAttached("serial-mouse", true));

        Assert.True(_vm.SetExpansionAttached("com1", false));

        Assert.False(_vm.HasCom1);
        Assert.False(_vm.HasSerialMouse);
    }

    [Fact]
    public void LptPrinter_AndCovox_ShareOnePort()
    {
        Assert.True(_vm.SetExpansionAttached("parallel-covox", true));
        Assert.False(_vm.Expansions.Single(e => e.Id == "lpt1-printer").IsAvailable);

        _ = _vm.SetExpansionAttached("lpt1-printer", true);
        Assert.False(_vm.HasLptPrinter);

        Assert.True(_vm.SetExpansionAttached("parallel-covox", false));
        Assert.True(_vm.SetExpansionAttached("lpt1-printer", true));
        Assert.True(_vm.HasLptPrinter);
        Assert.Equal("fx80", _vm.PrinterStatus?.ProfileId);
    }

    [Fact]
    public void Cassette_TapeNeedsTheDeck_ThenPlaysAndEjects()
    {
        string tape = Path.Combine(_folder, "program.wav");
        File.WriteAllBytes(tape, MakeWav(sampleRate: 22_050, samples: 2_000));

        Assert.False(_vm.LoadTape(tape), "the deck is not fitted");

        Assert.True(_vm.SetExpansionAttached("cassette", true));
        Assert.True(_vm.LoadTape(tape));
        Assert.Equal(tape, _session.TapePath, ignoreCase: true);
        Assert.True(_vm.TapeControl("play"));
        Assert.True(_vm.TapeControl("eject"));
        Assert.Null(_session.TapePath);
        Assert.False(_vm.TapeControl("unknown"));
    }

    [Fact]
    public void PrinterOutputFile_IsAppendedTo()
    {
        string output = Path.Combine(_folder, "printer.txt");

        _vm.SetPrinterOutputFile(output);

        Assert.Equal(Path.GetFullPath(output), _vm.PrinterOutputFile, ignoreCase: true);
        _vm.SetPrinterOutputFile(null);
        Assert.Null(_vm.PrinterOutputFile);
    }

    /// <summary>A mono 16-bit PCM WAV with a square wave, enough for the cassette deck to load.</summary>
    private static byte[] MakeWav(int sampleRate, int samples)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.ASCII, leaveOpen: true);
        int dataBytes = samples * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataBytes);
        for (int i = 0; i < samples; i++) writer.Write((short)((i / 20) % 2 == 0 ? 8000 : -8000));
        writer.Flush();
        return stream.ToArray();
    }
}
