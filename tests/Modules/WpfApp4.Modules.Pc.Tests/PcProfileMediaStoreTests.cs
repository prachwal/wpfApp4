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
    public void Store_PersistsAllDrivesPerProfile_AndPreservesLegacyWritableJson()
    {
        string storePath = Path.Combine(_folder, "pc-profile-media.json");
        string hdd = Path.Combine(_folder, "disk.img");
        string floppyA = Path.Combine(_folder, "a.img");
        string floppyB = Path.Combine(_folder, "b.img");
        string iso = Path.Combine(_folder, "cd.iso");
        File.WriteAllBytes(hdd, new byte[512]);
        File.WriteAllBytes(floppyA, new byte[512]);
        File.WriteAllBytes(floppyB, new byte[512]);
        File.WriteAllBytes(iso, new byte[512]);

        // Legacy JSON with "Writable" instead of "HardDiskWritable"
        File.WriteAllText(storePath, $$"""
            {
              "pc5150-mda": {
                "HardDiskPath": {{System.Text.Json.JsonSerializer.Serialize(hdd)}},
                "Writable": false
              }
            }
            """);

        PcProfileMediaStore store = new(storePath);
        PcProfileMediaEntry? legacyEntry = store.GetEntry("PC5150-MDA");
        Assert.NotNull(legacyEntry);
        Assert.Equal(Path.GetFullPath(hdd), legacyEntry!.HardDiskPath);
        Assert.False(legacyEntry.HardDiskWritable);
        Assert.False(store.GetHardDisk("pc5150-mda")!.Writable);

        store.SetFloppy("pc5150-mda", 0, floppyA, writable: true);
        store.SetFloppy("pc5150-mda", 1, floppyB, writable: false);
        store.SetCdRom("pc5150-mda", iso);

        PcProfileMediaEntry? reloaded = new PcProfileMediaStore(storePath).GetEntry("pc5150-mda");
        Assert.NotNull(reloaded);
        Assert.Equal(Path.GetFullPath(hdd), reloaded!.HardDiskPath);
        Assert.False(reloaded.HardDiskWritable);
        Assert.Equal(Path.GetFullPath(floppyA), reloaded.FloppyAPath);
        Assert.True(reloaded.FloppyAWritable);
        Assert.Equal(Path.GetFullPath(floppyB), reloaded.FloppyBPath);
        Assert.False(reloaded.FloppyBWritable);
        Assert.Equal(Path.GetFullPath(iso), reloaded.CdRomPath);

        // Clearing HDD preserves floppies and CD-ROM
        store.SetHardDisk("pc5150-mda", null, false);
        Assert.Null(store.GetHardDisk("pc5150-mda"));
        PcProfileMediaEntry? afterClearHdd = store.GetEntry("pc5150-mda");
        Assert.NotNull(afterClearHdd);
        Assert.Equal(Path.GetFullPath(floppyA), afterClearHdd!.FloppyAPath);

        store.SetFloppy("pc5150-mda", 0, null, false);
        store.SetFloppy("pc5150-mda", 1, null, false);
        store.SetCdRom("pc5150-mda", null);
        Assert.Null(new PcProfileMediaStore(storePath).GetEntry("pc5150-mda"));
    }

    [Fact]
    public void ViewModel_PersistsAndRestoresFloppies_OnMountFirstUseAndProfileSwitch()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        string xtIdeRom = Path.Combine(_folder, "xtide.rom");
        File.WriteAllBytes(xtIdeRom, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        string floppyA = Path.Combine(_folder, "a.img");
        File.WriteAllBytes(floppyA, new byte[368_640]);
        string floppyB = Path.Combine(_folder, "b.img");
        File.WriteAllBytes(floppyB, new byte[368_640]);
        string storePath = Path.Combine(_folder, "pc-profile-media.json");

        PcProfileMediaStore store = new(storePath);
        using (PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.BiosFile => bios,
            PcEmulatorSession.XtIdeRomFile => xtIdeRom,
            _ => null,
        }))
        using (PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: store))
        {
            vm.MountFirstUseMedia();
            // On XT, MountFirstUseMedia boots with either a fitting floppy in A: or XT-IDE + HDD in C:
            Assert.True(session.FloppyPath(0) is not null || (session.HasXtIde && session.HardDiskPath is not null));

            Assert.True(vm.InsertDisk(floppyA, 0));
            Assert.True(vm.InsertDisk(floppyB, 1));
            Assert.Equal(Path.GetFullPath(floppyA), store.GetEntry(vm.SelectedProfileId)?.FloppyAPath);
            Assert.Equal(Path.GetFullPath(floppyB), store.GetEntry(vm.SelectedProfileId)?.FloppyBPath);
        }

        // Fresh session/ViewModel restores saved floppies A: and B: in constructor
        using (PcEmulatorSession session2 = new(name => name == PcEmulatorSession.BiosFile ? bios : null))
        using (PcViewModel vm2 = new(session2, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: new PcProfileMediaStore(storePath)))
        {
            Assert.Equal(Path.GetFullPath(floppyA), session2.FloppyPath(0));
            Assert.Equal(Path.GetFullPath(floppyB), session2.FloppyPath(1));

            Assert.True(vm2.EjectDisk(0));
            Assert.Null(new PcProfileMediaStore(storePath).GetEntry(vm2.SelectedProfileId)?.FloppyAPath);
            Assert.Equal(Path.GetFullPath(floppyB), new PcProfileMediaStore(storePath).GetEntry(vm2.SelectedProfileId)?.FloppyBPath);
        }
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
