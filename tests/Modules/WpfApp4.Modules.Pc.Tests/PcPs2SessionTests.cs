using System.IO;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// T15 stage 1a: IBM PS/2 Model 25 and 30 built from the configuration presets (no profiles of their own): 8 MHz 8086 on the XT core,
/// CGA instead of MCGA, own BIOS file before the GLaBIOS.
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

    private string WriteBios(string name, int length, byte[] program)
    {
        string path = Path.Combine(_folder, name);
        byte[] bios = new byte[length];
        Array.Fill(bios, (byte)0xF4);
        program.CopyTo(bios, length - 0x2000);
        bios[length - 16] = 0xEA; // JMP FAR F000:E000
        bios[length - 15] = 0x00;
        bios[length - 14] = 0xE0;
        bios[length - 13] = 0x00;
        bios[length - 12] = 0xF0;
        File.WriteAllBytes(path, bios);
        return path;
    }

    private static Holder Preset(string id) => new(PcPresets.All.Single(item => item.Id == id));

    private sealed record Holder(WpfApp4.Emu.Abstractions.Configuration.Machines.MachineConfiguration Config);

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void ThePresetApplies_AndRunsAt8MegahertzWithAnOwnBios(string board)
    {
        string own = WriteBios($"{board}-bios.rom", 0x2000, PcEmulatorSessionTests.WriteHello);
        PcEmulatorSession session = Session(name => name == $"{board}-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset(board).Config));
        Assert.True(session.HasBios);
        _ = session.StepFrame();

        Assert.NotNull(session.ActiveConfiguration);
        Assert.Equal(board, session.ActiveConfiguration!.Id);
        Assert.Null(session.ConfigurationRefusal);
        Assert.Equal(8_000_000, session.ClockHz);
        Assert.Equal("Intel 8086", session.CpuArchitecture);
        Assert.Equal([PcMappingSubstitutions.McgaAsCga], session.Substitutions);
        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
        long frame = 8_000_000 / PcEmulatorSession.FramesPerSecond;
        Assert.InRange(session.TotalCycles, frame, frame + 4096); // one frame of the 8 MHz clock, not 4.77 MHz
    }

    [Fact]
    public void AnOwnBiosOf64Kib_IsTakenToo()
    {
        string own = WriteBios("ibm-ps2-30-bios.rom", 0x10000, PcEmulatorSessionTests.WriteHello);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-30-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset("ibm-ps2-30").Config));
        _ = session.StepFrame();

        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAnOwnBios_TheGlaBiosIsUsed_AndWithNeither_NoMachineStarts()
    {
        byte[] glabios = PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello);
        string path = Path.Combine(_folder, PcEmulatorSession.BiosFile);
        File.WriteAllBytes(path, glabios);
        PcEmulatorSession withGla = Session(name => name == PcEmulatorSession.BiosFile ? path : null);
        Assert.True(withGla.SetConfiguration(Preset("ibm-ps2-25").Config));

        _ = withGla.StepFrame();

        Assert.StartsWith("H", withGla.ReadScreenText(), StringComparison.Ordinal);

        PcEmulatorSession none = Session(_ => null);
        Assert.True(none.SetConfiguration(Preset("ibm-ps2-25").Config));
        Assert.False(none.HasBios);
        Assert.False(none.StepFrame());
        Assert.Equal(PcEmulatorSession.ErrorNoMachine, none.LastError);
    }

    [Fact]
    public void TheOwnBiosOfTheOtherModel_IsNotUsed()
    {
        string own = WriteBios("ibm-ps2-30-bios.rom", 0x2000, PcEmulatorSessionTests.WriteHello);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-30-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset("ibm-ps2-25").Config));

        Assert.False(session.HasBios);
    }

    [Fact]
    public void SaveState_IsRefusedAt8Megahertz()
    {
        string own = WriteBios("ibm-ps2-25-bios.rom", 0x2000, PcEmulatorSessionTests.WriteHello);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-25-bios.rom" ? own : null);
        Assert.True(session.SetConfiguration(Preset("ibm-ps2-25").Config));
        _ = session.StepFrame();

        Assert.Throws<NotSupportedException>(() => session.SaveState());
    }

    /// <summary>The real GLaBIOS on the PS/2 25 and 30 configuration reaches the "no disk" message. Skipped without the local ROM.</summary>
    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void RealGlaBios_BootsThePs2Configuration_ToTheNoDiskMessage(string board)
    {
        string? glabios = FindLocalRom(Path.Combine("ibm-pc-5150", PcEmulatorSession.BiosFile));
        if (glabios is null)
        {
            return; // skipped: the ROM is local only
        }

        PcEmulatorSession session = Session(name => name == PcEmulatorSession.BiosFile ? glabios : null);
        Assert.True(session.SetConfiguration(Preset(board).Config));

        string screen = string.Empty;
        for (int frame = 0; frame < 3_000 && !screen.Contains("Disk Boot Fail", StringComparison.Ordinal); frame++)
        {
            _ = session.StepFrame();
            if (frame % 20 == 0)
            {
                screen = session.ReadScreenText();
            }
        }

        Assert.True(screen.Contains("Disk Boot Fail", StringComparison.Ordinal), $"Screen: [{screen.Trim()}]");
        Assert.Contains("GLaBIOS", screen, StringComparison.Ordinal);
        Assert.Contains("Video  [ CGA ]", screen, StringComparison.Ordinal);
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
}
