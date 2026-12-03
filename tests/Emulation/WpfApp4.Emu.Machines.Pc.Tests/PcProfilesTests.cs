using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcProfilesTests
{
    [Fact]
    public void AllProfiles_HaveUniqueIdsAndTheCardInTheirName()
    {
        Assert.Equal(12, PcProfiles.All.Count);
        Assert.Equal(12, PcProfiles.All.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(PcProfiles.All, p => Assert.Contains(p.Video.ToString().ToLowerInvariant(), p.Id, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(PcVideoCard.Cga, false, false, false)]
    [InlineData(PcVideoCard.Mda, true, false, false)]
    [InlineData(PcVideoCard.Hercules, false, true, false)]
    [InlineData(PcVideoCard.Ega, false, false, true)]
    [InlineData(PcVideoCard.Vga, false, false, true)]
    public void Hardware_FollowsTheCard(PcVideoCard card, bool mda, bool hercules, bool ega)
    {
        PcProfile profile = PcProfiles.All.Single(p => p.Model == PcModel.Pc5150 && p.Video == card);

        PcHardware hardware = PcProfiles.Hardware(profile, xtIde: true);

        Assert.Equal((mda, hercules, ega), (hardware.MdaAdapter, hardware.HerculesAdapter, hardware.EgaAdapter));
        Assert.Equal(card == PcVideoCard.Vga, hardware.VgaAdapter);
        Assert.True(hardware.XtIde);
        Assert.True(profile.IsMonochrome == (mda || hercules));
    }

    [Fact]
    public void VgaProfiles_ReplaceTheEgaAdapterOnTheBoard()
    {
        PcAtHardware atVga = PcProfiles.AtHardware(PcProfiles.Find("ibm-pc-at-5170-vga")!);
        PcAtHardware atEga = PcProfiles.AtHardware(PcProfiles.Find("ibm-pc-at-5170-ega")!);

        Assert.Equal((true, true), (atVga.EgaAdapter, atVga.VgaAdapter));
        Assert.Equal((true, false), (atEga.EgaAdapter, atEga.VgaAdapter));
        Assert.True(PcProfiles.Hardware(PcProfiles.Find("ibm-pc-xt-5160-vga")!, xtIde: false).VgaAdapter);
    }

    [Fact]
    public void Profile_BuildsAnEightBitCpuAtThePcClock()
    {
        MachineProfile machine = PcProfiles.ToMachineProfile(PcProfiles.Find(PcProfiles.DefaultId)!);

        Assert.Equal("8086", machine.Cpu);
        Assert.Equal(PcMachine.ClockHz, machine.CpuClockHz);
        Assert.Equal(PcProfiles.DefaultId, machine.Name);
    }

    [Fact]
    public void Find_IsCaseInsensitiveAndRejectsUnknownIds()
    {
        Assert.NotNull(PcProfiles.Find("IBM-PC-5150-CGA"));
        Assert.NotNull(PcProfiles.Find("ibm-pc-at-5170-vga"));
        Assert.Null(PcProfiles.Find("ibm-pc-5150-xga"));
    }
}

public sealed class RawHardDiskImageWriteBackTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hdd-writeback").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ConsecutiveWrites_GoToTheSameFile_WithoutAConflictCopy()
    {
        string path = Path.Combine(_folder, "dos.img");
        File.WriteAllBytes(path, new byte[2064384]);

        using (RawHardDiskImage image = RawHardDiskImage.Open(path, writable: true))
        {
            byte[] first = new byte[RawHardDiskImage.SectorSize];
            Array.Fill(first, (byte)0xA1);
            byte[] second = new byte[RawHardDiskImage.SectorSize];
            Array.Fill(second, (byte)0xB2);

            // Each write records the file's new stamp; a second write must not mistake it for an outside change.
            image.WriteSector(0, first);
            image.WriteSector(1, second);
            image.WriteSector(2, second);

            Assert.Equal(path, image.FilePath);
        }

        Assert.Empty(Directory.GetFiles(_folder, "*.conflict-*"));
        byte[] disk = File.ReadAllBytes(path);
        Assert.Equal(0xA1, disk[0]);
        Assert.Equal(0xB2, disk[RawHardDiskImage.SectorSize]);
        Assert.Equal(0xB2, disk[2 * RawHardDiskImage.SectorSize]);
    }

    [Fact]
    public void ReadOnlyImage_RefusesWrites()
    {
        string path = Path.Combine(_folder, "ro.img");
        File.WriteAllBytes(path, new byte[2064384]);

        using RawHardDiskImage image = RawHardDiskImage.Open(path, writable: false);

        Assert.False(image.IsWritable);
        Assert.Throws<InvalidOperationException>(() => image.WriteSector(0, new byte[RawHardDiskImage.SectorSize]));
    }
}
