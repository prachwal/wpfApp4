using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// T15: IBM PS/2 Model 25 and 30 built from the configuration presets (no profiles of their own), with the MCGA (stage 1b). The 8 MHz XT core with the MCGA
/// (boot of the real GLaBIOS) is covered in Emu.Machines.Pc.Tests (McgaBootTests).
/// </summary>
public sealed class PcPs2SessionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-ps2").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private PcEmulatorSession Session(Func<string, string?> findRom)
    {
        PcEmulatorSession session = new(findRom);
        _sessions.Add(session);
        return session;
    }

    private string WriteBios(string name, int length)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(item => item.Id == id);

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void ThePreset_Applies_AndRunsAt8MegahertzThroughTheMcga(string board)
    {
        string bios = WriteFile(PcEmulatorSession.BiosFile, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        PcEmulatorSession session = Session(name => name == PcEmulatorSession.BiosFile ? bios : null);
        Assert.True(session.SetConfiguration(Preset(board)));

        _ = session.StepFrame();

        Assert.Null(session.ConfigurationRefusal);
        Assert.Equal(board, session.ActiveConfiguration!.Id);
        Assert.Equal(8_000_000, session.ClockHz);
        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal); // the text comes out of the MCGA window at B8000h
    }

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void ThePreset_RestoresMcgaState(string board)
    {
        string bios = WriteFile(PcEmulatorSession.BiosFile, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        PcEmulatorSession session = Session(name => name == PcEmulatorSession.BiosFile ? bios : null);
        Assert.True(session.SetConfiguration(Preset(board)));
        _ = session.StepFrame();

        byte[] saved = session.SaveState();
        _ = session.StepFrame();
        session.LoadState(saved);
        Assert.Equal(saved, session.SaveState());
    }

    [Fact]
    public void SaveState_RestoresAnUnlistedConfigurationInAnotherSession()
    {
        string bios = WriteFile(PcEmulatorSession.BiosFile, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        MachineConfiguration custom = Preset("ibm-ps2-25") with { Id = "custom-ps2", Name = "Custom PS/2", BuiltIn = false };
        PcEmulatorSession original = Session(name => name == PcEmulatorSession.BiosFile ? bios : null);
        Assert.True(original.SetConfiguration(custom));
        _ = original.StepFrame();
        byte[] saved = original.SaveState();

        PcEmulatorSession restored = Session(name => name == PcEmulatorSession.BiosFile ? bios : null);
        restored.LoadState(saved);

        Assert.Equal(custom.Id, restored.ActiveConfiguration?.Id);
        Assert.Equal(saved, restored.SaveState());
    }

    [Theory]
    [InlineData("ibm-ps2-25", 0x2000)]
    [InlineData("ibm-ps2-30", 0xA000)]
    [InlineData("ibm-ps2-30", 0x10000)]
    public void AnOwnBios_IsFoundByItsBoard(string board, int length)
    {
        string own = WriteBios($"{board}-bios.rom", length);
        PcEmulatorSession session = Session(name => name == $"{board}-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset(board)));

        Assert.True(session.HasBios);
    }

    /// <summary>64 KiB BIOS: the program at F000:E000 and the reset jump at FFFF0h.</summary>
    private static byte[] AtBios(byte[] program)
    {
        byte[] bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        program.CopyTo(bios, 0xE000);
        byte[] resetVector = [0xEA, 0x00, 0xE0, 0x00, 0xF0];
        resetVector.CopyTo(bios, 0xFFF0);
        return bios;
    }

    private string WriteFile(string name, byte[] bytes)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Theory]
    [InlineData("ibm-ps2-30-286")]
    [InlineData("ibm-ps2-50")]
    [InlineData("ibm-ps2-60")]
    public void TheAtPreset_Applies_AndRunsAtTenMegahertzWithVga(string board)
    {
        string bios = WriteFile(PcEmulatorSession.AtBiosFile, AtBios(PcEmulatorSessionTests.WriteHello));
        string vga = WriteFile(PcEmulatorSession.VgaOptionRomFile, new byte[0x8000]);
        PcEmulatorSession session = Session(name => name == PcEmulatorSession.AtBiosFile ? bios : name == PcEmulatorSession.VgaOptionRomFile ? vga : null);

        Assert.True(session.SetConfiguration(Preset(board)));
        _ = session.StepFrame();

        Assert.Null(session.ConfigurationRefusal);
        Assert.Equal(board, session.ActiveConfiguration!.Id);
        Assert.Equal(10_000_000, session.ClockHz);
        Assert.Equal("Intel 80286", session.CpuArchitecture);
        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnAtBios_IsTakenBeforeTheAtBios_AndOnly64Kib()
    {
        string own = WriteFile("ibm-ps2-50-bios.rom", AtBios(PcEmulatorSessionTests.WriteHello));
        string vga = WriteFile(PcEmulatorSession.VgaOptionRomFile, new byte[0x8000]);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-50-bios.rom" ? own : name == PcEmulatorSession.VgaOptionRomFile ? vga : null);
        Assert.True(session.SetConfiguration(Preset("ibm-ps2-50")));

        Assert.True(session.HasBios);
        _ = session.StepFrame();
        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);

        string small = WriteFile("ibm-ps2-60-bios.rom", new byte[0x2000]);
        PcEmulatorSession other = Session(name => name == "ibm-ps2-60-bios.rom" ? small : null);
        Assert.True(other.SetConfiguration(Preset("ibm-ps2-60")));
        Assert.False(other.HasBios); // an 8 KiB file does not fit the AT bus
    }

    /// <summary>The real AT BIOS with the VGA option ROM on the PS/2 286 presets reaches the VGA banner and, with no disk, ROM BASIC. Skipped without the local ROMs.</summary>
    [Theory]
    [InlineData("ibm-ps2-30-286")]
    [InlineData("ibm-ps2-50")]
    [InlineData("ibm-ps2-60")]
    public void RealAtBios_WithVga_BootsThePs2Preset_ToRomBasic(string board)
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-at-5170", PcEmulatorSession.AtBiosFile));
        string? vga = FindLocalRom(Path.Combine("ibm-vga", PcEmulatorSession.VgaOptionRomFile));
        if (bios is null || vga is null)
        {
            return; // skipped: the ROMs are local only
        }

        PcEmulatorSession session = Session(name => name == PcEmulatorSession.AtBiosFile ? bios : name == PcEmulatorSession.VgaOptionRomFile ? vga : null);
        Assert.True(session.SetConfiguration(Preset(board)));

        string screen = string.Empty;
        for (int frame = 0; frame < 3_000 && !screen.Contains("VGA/VBE Bios", StringComparison.Ordinal); frame++)
        {
            _ = session.StepFrame();
            if (frame % 10 == 0) screen = session.ReadScreenText();
        }

        Assert.True(screen.Contains("VGA/VBE Bios", StringComparison.Ordinal), $"Screen: [{screen.Trim()}]");
        Assert.Equal(board, session.ActiveConfiguration?.Id);
        for (int frame = 0; frame < 3_000 && !screen.Contains("Personal Computer Basic", StringComparison.Ordinal); frame++)
        {
            _ = session.StepFrame();
            if (frame % 20 == 0) screen = session.ReadScreenText();
        }

        Assert.True(screen.Contains("Personal Computer Basic", StringComparison.Ordinal), $"No disk: the AT BIOS ends in ROM BASIC. Screen: [{screen.Trim()}]");
    }

    /// <summary>
    /// T15.07: the ibm-ps2-50 preset on the real local AT BIOS and VGA option ROM reaches ROM BASIC, takes typed text (TypeText, as send_text does)
    /// and answers a command. Skipped without the local ROMs. The MCGA boot of the 25/30 (real GLaBIOS to "Disk Boot Fail") is McgaBootTests.
    /// </summary>
    [Fact]
    public void RealAtBios_Ps2Model50_AcceptsATypedCommandInRomBasic()
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-at-5170", PcEmulatorSession.AtBiosFile));
        string? vga = FindLocalRom(Path.Combine("ibm-vga", PcEmulatorSession.VgaOptionRomFile));
        if (bios is null || vga is null)
        {
            return; // skipped: the ROMs are local only
        }

        PcEmulatorSession session = Session(name => name == PcEmulatorSession.AtBiosFile ? bios : name == PcEmulatorSession.VgaOptionRomFile ? vga : null);
        Assert.True(session.SetConfiguration(Preset("ibm-ps2-50")));
        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("Personal Computer Basic", StringComparison.Ordinal), 6_000),
            $"ROM BASIC did not start. Screen: [{session.ReadScreenText().Trim()}]");
        for (int frame = 0; frame < 100; frame++) _ = session.StepFrame();

        Assert.True(session.TypeText("PRINT 2+2\r"));

        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("PRINT 2+2", StringComparison.Ordinal), 600),
            $"The text did not reach the screen. Screen: [{session.ReadScreenText().Trim()}]");
        Assert.True(StepUntil(session, () => session.ReadScreenText().Split('\n').Any(line => line.Trim() == "4"), 1_500),
            $"PRINT 2+2 gave no 4. Screen: [{session.ReadScreenText().Trim()}]");
    }

    private static bool StepUntil(PcEmulatorSession session, Func<bool> condition, int maxFrames)
    {
        for (int frame = 0; frame < maxFrames; frame++)
        {
            _ = session.StepFrame();
            if (frame % 5 == 0 && condition()) return true;
        }

        return condition();
    }

    private static string? FindLocalRom(string relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", relative);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    [Fact]
    public void TheOwnBiosOfTheOtherModel_IsNotUsed()
    {
        string own = WriteBios("ibm-ps2-30-bios.rom", 0x2000);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-30-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset("ibm-ps2-25")));

        Assert.False(session.HasBios);
    }
}
