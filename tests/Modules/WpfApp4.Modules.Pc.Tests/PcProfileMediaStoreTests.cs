using System.IO;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcProfileMediaStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-profile-media").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Store_PersistsAndClearsHardDiskPerProfile()
    {
        string storePath = Path.Combine(_folder, "pc-profile-media.json");
        string img = Path.Combine(_folder, "disk.img");
        File.WriteAllBytes(img, new byte[512]);

        PcProfileMediaStore store = new(storePath);
        store.SetHardDisk("pc5150-mda", img, writable: true);

        PcProfileMediaStore reloaded = new(storePath);
        PcProfileMediaStore.Entry? entry = reloaded.GetHardDisk("PC5150-MDA");
        Assert.NotNull(entry);
        Assert.Equal(Path.GetFullPath(img), entry!.HardDiskPath);
        Assert.True(entry.Writable);

        reloaded.SetHardDisk("pc5150-mda", null, false);
        Assert.Null(new PcProfileMediaStore(storePath).GetHardDisk("pc5150-mda"));
    }

    [Fact]
    public void ViewModel_RestoresSavedHardDisk_OnMountFirstUseAndProfileSwitch()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        string img = Path.Combine(_folder, "xt-disk.img");
        File.WriteAllBytes(img, new byte[306 * 4 * 17 * 512]);
        string storePath = Path.Combine(_folder, "pc-profile-media.json");

        PcProfileMediaStore store = new(storePath);
        store.SetHardDisk("pc5150-mda", img, writable: false);

        using PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios : null);
        using PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: store);

        Assert.True(vm.SelectProfile("pc5150-mda"));
        Assert.True(session.HasXtIde);
        Assert.Equal("xt-disk.img", session.DescribeHardDisk()?.ImageName);

        // Fresh session/ViewModel on the same profile restores the saved HDD via MountFirstUseMedia
        using PcEmulatorSession session2 = new(name => name == PcEmulatorSession.BiosFile ? bios : null);
        session2.SelectProfile("pc5150-mda");
        using PcViewModel vm2 = new(session2, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: new PcProfileMediaStore(storePath));
        vm2.MountFirstUseMedia();

        Assert.True(session2.HasXtIde);
        Assert.Equal("xt-disk.img", session2.DescribeHardDisk()?.ImageName);
    }
}
