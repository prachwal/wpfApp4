using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>T16 stage 2: the Generic PC 386 profile (80386 on the AT bus, Bochs legacy BIOS, VGA).</summary>
public sealed class Pc386SessionTests : IDisposable
{
    internal const string Profile = "pc386-vga";

    // MOV EAX,12345678h (66 B8 ...) / HLT: only an 80386 core keeps the whole EAX.
    private static readonly byte[] LoadEax = [0x66, 0xB8, 0x78, 0x56, 0x34, 0x12, 0xF4];

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-386").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private PcEmulatorSession Session(bool withBios = true)
    {
        string bios = Path.Combine(_folder, "bios.bin");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        LoadEax.CopyTo(image, 0xE000);
        new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(image, 0xFFF0); // JMP FAR F000:E000
        File.WriteAllBytes(bios, image);
        string vga = Path.Combine(_folder, "vga.bin");
        byte[] option = new byte[0x2000];
        option[0] = 0x55; option[1] = 0xAA; option[2] = 0x10;
        File.WriteAllBytes(vga, option);
        PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.Bios386File when withBios => bios,
            PcEmulatorSession.VgaOptionRomFile => vga,
            _ => null,
        }, cmosDirectory: Path.Combine(_folder, "cmos"));
        _sessions.Add(session);
        Assert.True(session.SelectProfile(Profile));
        return session;
    }

    [Fact]
    public void Profile_IsListed_AndDescribesThe386()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.Contains(session.Profiles, p => p.Id == Profile);
        Assert.True(session.IsAt);
        Assert.True(session.Is386);
        Assert.Equal("Intel 80386", session.CpuArchitecture);
        Assert.Equal(20_000_000, session.ClockHz);
        Assert.Equal(PcEmulatorSession.Bios386File, session.BiosFileName);
        Assert.Equal(PcEmulatorSession.Rom386Folder, session.RomFolderName);
        Assert.False(session.HasBios);

        Assert.True(session.SelectProfile("pc5170-ega"));
        Assert.False(session.Is386);
        Assert.Equal("Intel 80286", session.CpuArchitecture);
    }

    [Fact]
    public void NoMachineStartsWithoutTheBios()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.False(session.StepFrame());
        Assert.Equal(PcEmulatorSession.ErrorNoMachine, session.LastError);
        Assert.Null(session.ActiveConfiguration);
    }

    [Fact]
    public void Machine_RunsThe386Core_AndExposesItsThirtyTwoBitRegisters()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.HasBios);

        session.StepFrame();

        Assert.NotNull(session.ActiveConfiguration);
        Assert.True(session.IsHalted);
        Assert.Equal(0x12345678u, session.ReadRegisters().Single(r => r.Name == "EAX").Value);
    }
}
