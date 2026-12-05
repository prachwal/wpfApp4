using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>T17.13 stage A: an hdd-folder on drive D: of the AT reaches the guest only with consent, inside the image directory, and one machine at a time.</summary>
public sealed class PcHostFolderSessionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pc-hostfolder").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_root, recursive: true);
    }

    private PcEmulatorSession NewSession(string path = "shared", bool createFolder = true, string? imageRoot = "")
    {
        string bios = Path.Combine(_root, $"at-{Guid.NewGuid():N}.rom");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        new byte[] { 0xEB, 0xFE }.CopyTo(image, 0xE000);
        new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(image, 0xFFF0);
        File.WriteAllBytes(bios, image);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : null) { ImageRoot = imageRoot == "" ? _root : imageRoot };
        _sessions.Add(session);
        Assert.True(session.SelectProfile(PcAtSessionTests.AtProfile));
        MachineConfiguration at = session.Configuration;
        Dictionary<string, string> settings = new() { ["path"] = path };
        Assert.True(session.SetConfiguration(at with
        {
            Components = [.. at.Components.Select(c => c.ComponentId == CardIds.FdcHdcAt
                ? c with { Attachments = new Dictionary<string, PlacedAttachment>(c.Attachments ?? new Dictionary<string, PlacedAttachment>()) { ["hd1"] = new(AttachmentIds.HardDiskFolder, settings) } }
                : c)],
        }));
        if (createFolder && !path.Contains("..", StringComparison.Ordinal))
        {
            _ = Directory.CreateDirectory(Path.Combine(_root, path));
        }

        return session;
    }

    [Fact]
    public void WithoutConsent_TheFolderIsNotConnected()
    {
        PcEmulatorSession session = NewSession();
        session.RefreshHostFolders();
        Assert.True(((IMachineDebugSession)session).EnsureInitialized());

        Assert.False(session.HostFolderConsent);
        Assert.Equal(PcEmulatorSession.HostFolderNoConsent, session.HostFolderStatus);
        Assert.Empty(session.HostFolders);
        Assert.DoesNotContain(((IMediaHolder)session).MediaInUse, use => use.Slot.StartsWith(MediaLocks.HostFolderSlotPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void WithConsent_TheFolderIsClaimedAsAWritableMedium_AndRevokingReleasesIt()
    {
        PcEmulatorSession session = NewSession();
        File.WriteAllText(Path.Combine(_root, "shared", "a.txt"), "x");
        Assert.True(((IMachineDebugSession)session).EnsureInitialized());

        session.HostFolderConsent = true;

        Assert.Equal(PcEmulatorSession.HostFolderMounted, session.HostFolderStatus);
        MediaUse use = Assert.Single(((IMediaHolder)session).MediaInUse, u => u.Slot.StartsWith(MediaLocks.HostFolderSlotPrefix, StringComparison.Ordinal));
        Assert.True(use.Writable);
        Assert.Equal(Path.Combine(Path.GetFullPath(_root), "shared"), use.Path);

        session.HostFolderConsent = false;

        Assert.Equal(PcEmulatorSession.HostFolderNoConsent, session.HostFolderStatus);
        Assert.Empty(session.HostFolders);
        Assert.DoesNotContain(((IMediaHolder)session).MediaInUse, u => u.Slot.StartsWith(MediaLocks.HostFolderSlotPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void AnotherMachineWithTheSameFolder_IsRefusedAsBusy_AndGetsItAfterTheFirstLetsGo()
    {
        PcEmulatorSession first = NewSession();
        PcEmulatorSession second = NewSession(createFolder: false);
        first.HostFolderConsent = true;

        second.HostFolderConsent = true;

        Assert.Equal(PcEmulatorSession.HostFolderMounted, first.HostFolderStatus);
        Assert.Equal(PcEmulatorSession.HostFolderBusy, second.HostFolderStatus);
        Assert.Equal(MediaInUseException.MessageKey, second.LastError);
        Assert.Empty(second.HostFolders);

        first.HostFolderConsent = false;
        second.RefreshHostFolders();

        Assert.Single(second.HostFolders);
    }

    [Fact]
    public void ANestedFolder_ConflictsWithItsParent()
    {
        PcEmulatorSession outer = NewSession("outer");
        PcEmulatorSession inner = NewSession("outer/inner");
        outer.HostFolderConsent = true;

        inner.HostFolderConsent = true;

        Assert.Equal(PcEmulatorSession.HostFolderBusy, inner.HostFolderStatus);
    }

    [Theory]
    [InlineData("..\\outside")]
    [InlineData("a/../../outside")]
    [InlineData("C:\\Windows")]
    public void APathLeavingTheImageDirectory_IsRefused_EvenWithConsent(string path)
    {
        PcEmulatorSession session = NewSession(path, createFolder: false);

        session.HostFolderConsent = true;

        Assert.Equal(PcEmulatorSession.HostFolderRefused, session.HostFolderStatus);
        Assert.Empty(session.HostFolders);
    }

    [Fact]
    public void AMissingFolder_IsCreatedOnConsent_NotBefore()
    {
        PcEmulatorSession session = NewSession(createFolder: false);
        string folder = Path.Combine(_root, "shared");

        Assert.False(Directory.Exists(folder));
        Assert.Equal(PcEmulatorSession.HostFolderNoConsent, session.HostFolderStatus);

        session.HostFolderConsent = true;

        Assert.True(Directory.Exists(folder));
        Assert.NotEqual(PcEmulatorSession.HostFolderMissing, session.HostFolderStatus);
    }

    [Fact]
    public void ChooseHostFolder_StoresARelativePath_AndRefusesOutsideTheRoot()
    {
        PcEmulatorSession session = NewSession();
        string inside = Directory.CreateDirectory(Path.Combine(_root, "mine", "docs")).FullName;

        Assert.Null(session.ChooseHostFolder(inside));
        Assert.Equal("mine/docs", PcHardwareMapper.HardDiskFolders(session.Configuration).Single().Path);
        Assert.False(session.HostFolderConsent);

        string outside = Directory.CreateTempSubdirectory("pc-outside").FullName;
        try
        {
            Assert.NotNull(session.ChooseHostFolder(outside));
            Assert.NotNull(session.ChooseHostFolder(_root));
            Assert.Equal("mine/docs", PcHardwareMapper.HardDiskFolders(session.Configuration).Single().Path);
        }
        finally
        {
            Directory.Delete(outside);
        }
    }

    [Fact]
    public void CreateHostFolder_CreatesUnderTheRoot_AndValidatesTheName()
    {
        PcEmulatorSession session = NewSession();

        Assert.Null(session.CreateHostFolder("fresh"));
        Assert.True(Directory.Exists(Path.Combine(_root, "fresh")));
        Assert.Equal("fresh", PcHardwareMapper.HardDiskFolders(session.Configuration).Single().Path);

        foreach (string bad in (string[])["", " ", "..", "a/b", "a\\b", "x..y", "C:", "name."])
        {
            Assert.NotNull(session.CreateHostFolder(bad));
        }
    }

    [Theory]
    [InlineData("generic-pc-286")]
    [InlineData("generic-pc-286-mda")]
    [InlineData("generic-pc-286-hercules")]
    [InlineData("generic-pc-386")]
    [InlineData("ibm-pc-5170")]
    [InlineData("pc-286-ega-adlib")]
    [InlineData("pc-386-vga-sb")]
    public void AtPresets_ShareADefaultFolder(string presetId)
    {
        MachineConfiguration preset = PcModuleConfigurations.Catalog.Presets.Single(p => p.Id == presetId);

        Assert.Equal($"{presetId}/shared", PcHardwareMapper.HardDiskFolders(preset).Single().Path);
    }

    [Fact]
    public void WithoutAnImageDirectory_NothingIsShared()
    {
        PcEmulatorSession session = NewSession(imageRoot: null);

        session.HostFolderConsent = true;

        Assert.Equal(PcEmulatorSession.HostFolderRefused, session.HostFolderStatus);
    }

    [Fact]
    public void AConfigurationWithoutAFolder_HasNothingToConsentTo()
    {
        PcEmulatorSession session = new(_ => null) { ImageRoot = _root };
        _sessions.Add(session);
        Assert.True(session.SelectProfile(PcAtSessionTests.AtProfile));

        Assert.Equal(PcEmulatorSession.HostFolderNone, session.HostFolderStatus);
    }
}
