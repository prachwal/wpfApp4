using System.IO;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class MediaLocksTests
{
    private sealed class Holder : IMediaHolder, IDisposable
    {
        public Holder() => MediaLocks.Register(this);

        public List<MediaUse> Media { get; } = [];

        public IReadOnlyList<MediaUse> MediaInUse => Media;

        public void Dispose() => MediaLocks.Unregister(this);
    }

    [Fact]
    public void ReadersShare_AWriterIsAlone_AndADriveCanSwapItsOwnMedium()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.img");
        using Holder first = new();
        using Holder second = new();
        first.Media.Add(new MediaUse("a", path, Writable: false));

        Assert.False(MediaLocks.IsTaken(second, "a", path, writable: false));
        Assert.True(MediaLocks.IsTaken(second, "a", path, writable: true));
        Assert.False(MediaLocks.IsTaken(first, "a", path, writable: true));
        Assert.True(MediaLocks.IsTaken(first, "b", path, writable: true)); // a second drive of the same machine

        first.Media[0] = new MediaUse("a", path, Writable: true);
        Assert.True(MediaLocks.IsTaken(second, "a", path.ToUpperInvariant(), writable: false));
        Assert.Throws<MediaInUseException>(() => MediaLocks.Claim(second, "a", path, writable: false));

        first.Dispose();
        Assert.False(MediaLocks.IsTaken(second, "a", path, writable: true));
    }

    /// <summary>
    /// Every drive that can write to a file, on the real machine modules: while one copy has the file, another is
    /// refused; removing the first one frees it.
    /// </summary>
    [Theory]
    [InlineData("emulator", "disk", ".d64", 174848)]
    [InlineData("vic20", "disk", ".d64", 174848)]
    [InlineData("plus4", "disk", ".d64", 174848)]
    [InlineData("pet", "disk", ".d64", 174848)]
    [InlineData("vic20", "tape", ".tap", 0)]
    [InlineData("apple1", "tape", ".wav", 0)]
    [InlineData("trs80", "tape", ".wav", 0)]
    [InlineData("trs80", "disk", ".dsk", 89600)]
    public void TwoCopies_CannotBothHaveAFileOneOfThemWrites(string moduleId, string kind, string extension, int length)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
        try
        {
            if (length > 0)
            {
                File.WriteAllBytes(path, new byte[length]); // a length of 0 means a tape the first machine creates
            }

            using ServiceProvider provider = MachineInstancesTests.BuildProvider(new MachineInstancesTests.MemorySettings());
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            MachineInstance first = machines.Add(moduleId);
            IEmulatorRuntimeController one = Ready(machines, first, moduleId);
            IEmulatorRuntimeController two = Ready(machines, machines.Add(moduleId), moduleId);
            Func<IEmulatorRuntimeController, bool> insert = kind == "disk" ? m => m.InsertDisk(path) : m => m.LoadTape(path);

            Assert.True(insert(one), "first insert");
            // TRS-80 disks go in write protected, so both may read until one of them allows writing.
            if (moduleId == "trs80" && kind == "disk")
            {
                Assert.True(insert(two), "second reader");
                Assert.False(((IEmulatorExpansionController)one).SetExpansionAttached("drive-0-write", true));
                Assert.True(two.EjectDisk());
                Assert.True(((IEmulatorExpansionController)one).SetExpansionAttached("drive-0-write", true));
            }

            Assert.False(insert(two), "second insert");

            _ = machines.Remove(first);
            Assert.True(insert(two), "after the first machine was removed");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadOnlyDiskFile_CanBeInTwoC64s()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.d64");
        try
        {
            File.WriteAllBytes(path, new byte[174848]);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            using ServiceProvider provider = MachineInstancesTests.BuildProvider(new MachineInstancesTests.MemorySettings());
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();

            Assert.True(Ready(machines, machines.Add("emulator"), "emulator").InsertDisk(path));
            Assert.True(Ready(machines, machines.Add("emulator"), "emulator").InsertDisk(path));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    [Fact]
    public void CpmFolder_ThatOneMachineWrites_IsNotMountedByAnother()
    {
        string folder = Directory.CreateTempSubdirectory("wpfapp4-cpm-").FullName;
        try
        {
            using ServiceProvider provider = MachineInstancesTests.BuildProvider(new MachineInstancesTests.MemorySettings());
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            IEmulatorRuntimeController one = (IEmulatorRuntimeController)machines.Open(machines.Add("cpm"));
            IEmulatorRuntimeController two = (IEmulatorRuntimeController)machines.Open(machines.Add("cpm"));

            Assert.True(one.InsertDisk(folder)); // write protected, so both may
            Assert.True(two.InsertDisk(folder));
            Assert.False(((IEmulatorExpansionController)one).SetExpansionAttached("drive-a-write", true));
            Assert.True(two.EjectDisk());
            Assert.True(((IEmulatorExpansionController)one).SetExpansionAttached("drive-a-write", true));
            Assert.False(two.InsertDisk(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static IEmulatorRuntimeController Ready(MachineInstances machines, MachineInstance instance, string moduleId)
    {
        IEmulatorRuntimeController machine = (IEmulatorRuntimeController)machines.Open(instance);
        _ = machine.PowerOn();
        _ = machine.Start(); // the C64 builds its drives when it first runs
        _ = machine.Stop();
        if (machine is IEmulatorExpansionController expansions)
        {
            if (moduleId == "trs80")
            {
                _ = expansions.SetExpansionAttached("expansion-interface", true);
                _ = expansions.SetExpansionAttached("drive-0", true);
            }
            else if (moduleId is "vic20" or "plus4" or "pet")
            {
                _ = expansions.SetExpansionAttached("disk-write", true);
            }
        }

        return machine;
    }
}
