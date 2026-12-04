using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// T15: IBM PS/2 Model 25 and 30 built from the configuration presets (no profiles of their own). MCGA does not exist yet (stage 1b), so the
/// presets are refused at start; the 8 MHz XT core (boot of the real GLaBIOS) is covered in Emu.Machines.Pc.Tests (PcEightMegahertzBootTests).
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
    public void ThePresetWithMcga_IsRefusedAtStart_WithTheMcgaGapOnly(string board)
    {
        PcEmulatorSession session = Session(_ => null);
        Assert.True(session.SetConfiguration(Preset(board)));

        Assert.False(session.StepFrame());

        Assert.Null(session.ActiveConfiguration);
        Assert.Equal(PcEmulatorSession.ErrorConfigUnsupported, session.LastError);
        Assert.Equal([PcMappingGaps.Mcga], session.ConfigurationRefusal!.Items);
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

    [Fact]
    public void TheOwnBiosOfTheOtherModel_IsNotUsed()
    {
        string own = WriteBios("ibm-ps2-30-bios.rom", 0x2000);
        PcEmulatorSession session = Session(name => name == "ibm-ps2-30-bios.rom" ? own : null);

        Assert.True(session.SetConfiguration(Preset("ibm-ps2-25")));

        Assert.False(session.HasBios);
    }
}
