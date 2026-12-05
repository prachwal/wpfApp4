using System.IO;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>Default boot media of a new copy: a hard disk when the profile has a controller, else a floppy in A:, from fake images in a temporary folder.</summary>
public sealed class PcDefaultMediaTests : IDisposable
{
    private const int Floppy144 = 1_474_560;
    private const int Hdd10 = 10_653_696;

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-default-media").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private string Rom(string name, int length)
    {
        string path = Path.Combine(_folder, name);
        if (!File.Exists(path))
        {
            byte[] data = new byte[length];
            Array.Fill(data, (byte)0xF4);
            data[0] = 0x55; data[1] = 0xAA; data[2] = 0x10; // option ROM signature, 8 KiB
            File.WriteAllBytes(path, data);
        }

        return path;
    }

    private PcEmulatorSession Session(string profileId)
    {
        PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.BiosFile => Rom(name, 0x2000),
            PcEmulatorSession.AtBiosFile or PcEmulatorSession.Bios386File => Rom(name, 0x10000),
            PcEmulatorSession.VgaOptionRomFile => Rom(name, 0x2000),
            _ => null,
        }, cmosDirectory: Path.Combine(_folder, "cmos"));
        _sessions.Add(session);
        Assert.True(session.SelectProfile(profileId));
        return session;
    }

    private static string Library(params (string Name, int Length)[] files)
    {
        string directory = Directory.CreateTempSubdirectory("lib").FullName;
        foreach ((string name, int length) in files)
        {
            File.WriteAllBytes(Path.Combine(directory, name), new byte[length]);
        }

        return directory;
    }

    private static string Mounted(PcEmulatorSession session, string directory)
    {
        _ = session.MountDefaultHardDisk(directory);
        _ = session.MountDefaultFloppy(directory);
        return $"{Path.GetFileName(session.HardDiskPath)}|{Path.GetFileName(session.FloppyPath(0))}";
    }

    [Fact]
    public void HardDisk_PrefersTheFolderNamedImage_ThenFreedos_FallsBackToGames_AndNeverFloppy()
    {
        string root = Directory.CreateTempSubdirectory("root").FullName;
        string named = Directory.CreateDirectory(Path.Combine(root, "generic-pc-386")).FullName;
        foreach (string name in new[] { "a-games-hdd.img", "a-floppy.img", "freedos-hdd-10mb.img", "generic-pc-386-hdd-60mb.img" })
        {
            File.WriteAllBytes(Path.Combine(named, name), new byte[Hdd10]);
        }

        Assert.Equal("generic-pc-386-hdd-60mb.img|", Mounted(Session("pc386-vga"), named));

        string freedos = Library(("pcdos-hdd-10mb.img", Hdd10), ("freedos-hdd-10mb.img", Hdd10), ("freedos-games-hdd-20mb.img", Hdd10));
        Assert.Equal("freedos-hdd-10mb.img|", Mounted(Session("pc5170-ega"), freedos));

        string onlyGames = Library(("pcdos-games-hdd-32mb.img", Hdd10));
        Assert.Equal("pcdos-games-hdd-32mb.img|", Mounted(Session("pc5170-ega"), onlyGames));

        string onlyFloppy = Library(("boot-floppy.img", Floppy144));
        Assert.False(Session("pc5170-ega").MountDefaultHardDisk(onlyFloppy));
    }

    [Fact]
    public void MountDefaultFloppy_SkipsIncompatibleSize_AndMountsNextMatchingImgOrIma()
    {
        const int Floppy360 = 368_640;
        string directory = Library(
            ("a-floppy-invalid.img", 1000),
            ("b-floppy-360.ima", Floppy360));

        PcEmulatorSession xt = Session("pc5150-cga");
        Assert.True(xt.MountDefaultFloppy(directory));
        Assert.Equal("b-floppy-360.ima", Path.GetFileName(xt.FloppyPath(0)));
        Assert.Null(xt.LastError);
    }

    [Fact]
    public void CandidateImageDirectories_Includes8088FallbackOnlyForXtProfiles()
    {
        IReadOnlyList<string> xtDirs = Session("pc5150-cga").CandidateImageDirectories("ibm-pc-5150");
        Assert.Contains(xtDirs, d => d.EndsWith("generic-pc-8088", StringComparison.OrdinalIgnoreCase));

        IReadOnlyList<string> atDirs = Session("pc5170-ega").CandidateImageDirectories("ibm-pc-at-5170");
        Assert.DoesNotContain(atDirs, d => d.EndsWith("generic-pc-8088", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingFolder_DoesNothing_WithoutError()
    {
        PcEmulatorSession session = Session("pc5150-cga");
        string missing = Path.Combine(_folder, "missing");

        Assert.False(session.MountDefaultHardDisk(missing));
        Assert.False(session.MountDefaultFloppy(missing));
        Assert.Null(session.HardDiskPath);
        Assert.Null(session.FloppyPath(0));
    }

    [Fact]
    public void ChosenMedia_AreNeverReplaced()
    {
        string directory = Library(("freedos-hdd-10mb.img", Hdd10), ("freedos-floppy-144.img", Floppy144));
        string mine = Path.Combine(_folder, "mine.img");
        File.WriteAllBytes(mine, new byte[Floppy144]);

        PcEmulatorSession xt = Session("pc5150-cga");
        Assert.True(xt.InsertDisk(mine, 0));
        Assert.False(xt.MountDefaultFloppy(directory));
        Assert.Equal(Path.GetFullPath(mine), xt.FloppyPath(0));

        PcEmulatorSession at = Session("pc5170-ega");
        string chosen = Path.Combine(_folder, "chosen.img");
        File.WriteAllBytes(chosen, new byte[Hdd10]);
        Assert.True(at.InsertHardDisk(chosen, writable: false));
        Assert.False(at.MountDefaultHardDisk(directory));
        Assert.False(at.MountDefaultFloppy(directory));
        Assert.Null(at.FloppyPath(0));
        Assert.Equal(Path.GetFullPath(chosen), at.HardDiskPath);
    }

    [Fact]
    public void EveryProfile_GetsABootDisk_HardDiskWhenItHasAController_ElseTheFloppy()
    {
        foreach (string id in PcModuleConfigurations.Basic.Select(item => item.Id))
        {
            string directory = Library(("freedos-hdd-10mb.img", Hdd10), ("freedos-floppy-144.img", Floppy144)); // one per profile: a writable disk is held by one machine
            PcEmulatorSession session = Session(id);
            string result = Mounted(session, directory);
            if (session.HasHardDisk)
            {
                Assert.True(result == "freedos-hdd-10mb.img|", $"{id}: {result}");
            }
            else
            {
                Assert.True(result == "|freedos-floppy-144.img", $"{id}: {result}");
            }
        }
    }

    [Fact]
    public void ImageFolderKey_FollowsTheBoard_Ps2SharesTheXtFolder()
    {
        Assert.Equal("generic-pc-386", Session("pc386-vga").ImageFolderKey);
        Assert.Equal("ibm-pc-at-5170", Session("pc5170-ega").ImageFolderKey);
        Assert.Equal("ibm-pc-5150", Session("pc5150-cga").ImageFolderKey);

        ImageLibrary library = new(_folder);
        foreach (string board in new[] { "ibm-pc-5160", "ibm-ps2-25", "ibm-ps2-30", "ibm-ps2-30-286", "ibm-ps2-50", "ibm-ps2-60" })
        {
            Assert.EndsWith("ibm-pc-5150", library.MachineDirectory(board), StringComparison.Ordinal);
        }

        foreach (var preset in PcModuleConfigurations.Catalog.Presets.Where(item => item.BoardKey.StartsWith("ibm-ps2", StringComparison.Ordinal)))
        {
            PcEmulatorSession session = Session("pc5150-cga");
            Assert.True(session.SetConfiguration(preset), preset.Id);
            Assert.EndsWith("ibm-pc-5150", library.MachineDirectory(session.ImageFolderKey), StringComparison.Ordinal);
        }
    }
}
