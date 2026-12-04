using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>The images a configuration names (hd0, driveA, driveB, cd0) are put in the drives by the session; bad paths are listed, never thrown.</summary>
public sealed class PcConfiguredMediaTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pc-configured-media").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_root, recursive: true);
    }

    private PcEmulatorSession Session(string? hd = null, string? floppyA = null, bool writable = true)
    {
        PcEmulatorSession session = new(_ => null) { ImageRoot = _root };
        _sessions.Add(session);
        Assert.True(session.SelectProfile(PcAtSessionTests.AtProfile));
        MachineConfiguration at = session.Configuration;
        Dictionary<string, string> Settings(string image) => new() { ["image"] = image, ["writable"] = writable ? "true" : "false" };
        Assert.True(session.SetConfiguration(at with
        {
            Components = [.. at.Components.Select(c => c.ComponentId == CardIds.FdcHdcAt
                ? c with
                {
                    Attachments = new Dictionary<string, PlacedAttachment>(c.Attachments ?? new Dictionary<string, PlacedAttachment>())
                        .Concat(hd is null ? [] : [KeyValuePair.Create("hd0", new PlacedAttachment(AttachmentIds.HardDiskImage, Settings(hd)))])
                        .Concat(floppyA is null ? [] : [KeyValuePair.Create("driveA", new PlacedAttachment(AttachmentIds.Floppy35144, Settings(floppyA)))])
                        .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value),
                }
                : c)],
        }));
        return session;
    }

    private void Fake(string relative, int length)
    {
        string path = Path.Combine(_root, relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }

    [Fact]
    public void ConfiguredImages_AreMounted_WithTheirWriteSetting()
    {
        Fake("m/hd.img", 4_000_000);
        Fake("m/a.img", 1_474_560);

        PcEmulatorSession session = Session("m/hd.img", "m/a.img");

        Assert.Empty(session.ConfiguredMediaProblems);
        Assert.Equal("hd.img", session.DescribeHardDisk()!.ImageName);
        Assert.True(session.DescribeHardDisk()!.IsWritable);
        Assert.Equal(Path.Combine(Path.GetFullPath(_root), "m", "a.img"), session.FloppyPath(0));
    }

    [Fact]
    public void WithoutTheWritableSetting_TheImageIsReadOnly()
    {
        Fake("m/hd.img", 4_000_000);
        Assert.False(Session("m/hd.img", writable: false).DescribeHardDisk()!.IsWritable);
    }

    [Fact]
    public void MissingFile_DoesNotThrow_AndIsListed()
    {
        PcEmulatorSession session = Session("m/none.img");

        Assert.Null(session.DescribeHardDisk()!.ImageName);
        Assert.Contains("hd0: m/none.img: image not found", session.ConfiguredMediaProblems);
    }

    [Theory]
    [InlineData("../outside.img")]
    [InlineData("m/../../outside.img")]
    [InlineData("C:/outside.img")]
    [InlineData("/outside.img")]
    public void PathsOutsideTheImageDirectory_AreRefused(string path)
    {
        PcEmulatorSession session = Session(path);

        Assert.Null(session.DescribeHardDisk()!.ImageName);
        Assert.Single(session.ConfiguredMediaProblems);
    }

    [Fact]
    public void ConfiguredImage_WinsOverTheFirstUseDefault()
    {
        Fake("m/hd.img", 4_000_000);
        Fake("dflt/freedos-hdd-10mb.img", 4_000_000);
        PcEmulatorSession session = Session("m/hd.img");

        Assert.False(session.MountDefaultHardDisk(Path.Combine(_root, "dflt")));
        Assert.Equal("hd.img", session.DescribeHardDisk()!.ImageName);
    }
}
