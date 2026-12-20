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
    public async Task ConcurrentWriters_OnlyOneCanMount()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.img");
        using Holder first = new();
        using Holder second = new();
        using ManualResetEventSlim start = new();

        Task<bool> Mount(Holder holder) => Task.Run(() =>
        {
            start.Wait();
            lock (MediaLocks.Sync)
            {
                try
                {
                    MediaLocks.Claim(holder, "drive0", path, writable: true);
                    holder.Media.Add(new("drive0", path, true));
                    return true;
                }
                catch (MediaInUseException)
                {
                    return false;
                }
            }
        });

        Task<bool> one = Mount(first);
        Task<bool> two = Mount(second);
        start.Set();
        bool[] mounted = await Task.WhenAll(one, two);
        Assert.Single(mounted, success => success);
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

    [Fact]
    public void OneFileUnderTwoNames_IsRecognised()
    {
        string root = Directory.CreateTempSubdirectory("wpfapp4-links-").FullName;
        string junction = Path.Combine(root, "junction");
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "real")).FullName;
            string file = Path.Combine(folder, "disk.d64");
            File.WriteAllBytes(file, new byte[16]);
            string hardLink = Path.Combine(root, "hard.d64");
            Mklink($"/H \"{hardLink}\" \"{file}\"");
            Mklink($"/J \"{junction}\" \"{folder}\"");
            using Holder first = new();
            using Holder second = new();
            first.Media.Add(new MediaUse("a", file, Writable: true));

            Assert.True(MediaLocks.IsTaken(second, "a", hardLink, writable: false));
            Assert.True(MediaLocks.IsTaken(second, "a", Path.Combine(junction, "disk.d64"), writable: false));
            string copy = Path.Combine(root, "copy.d64");
            File.Copy(file, copy);
            Assert.False(MediaLocks.IsTaken(second, "a", copy, writable: true)); // equal content, another file
        }
        finally
        {
            if (Directory.Exists(junction))
            {
                Directory.Delete(junction); // the link only, before the recursive delete
            }

            Directory.Delete(root, recursive: true);
        }

        static void Mklink(string arguments)
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink " + arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
    }

    [Fact]
    public void HostFolders_AreWritableMedia_AndNestedOnesConflict()
    {
        string root = Directory.CreateTempSubdirectory("wpfapp4-hostfolders-").FullName;
        try
        {
            string outer = Directory.CreateDirectory(Path.Combine(root, "outer")).FullName;
            string inner = Directory.CreateDirectory(Path.Combine(outer, "inner")).FullName;
            string sibling = Directory.CreateDirectory(Path.Combine(root, "outer2")).FullName;
            using Holder first = new();
            using Holder second = new();
            first.Media.Add(new MediaUse(MediaLocks.HostFolderSlotPrefix + "hd1", outer, Writable: true));

            Assert.True(MediaLocks.IsTaken(second, MediaLocks.HostFolderSlotPrefix + "hd1", outer, writable: true));
            Assert.True(MediaLocks.IsTaken(second, MediaLocks.HostFolderSlotPrefix + "hd1", inner, writable: true));
            Assert.True(MediaLocks.IsTaken(second, "a", Path.Combine(inner, "disk.img"), writable: false)); // a file inside the writing folder
            Assert.False(MediaLocks.IsTaken(second, MediaLocks.HostFolderSlotPrefix + "hd1", sibling, writable: true)); // "outer2" is not inside "outer"
            Assert.False(MediaLocks.IsTaken(first, MediaLocks.HostFolderSlotPrefix + "hd1", inner, writable: true)); // the same drive changes its folder
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AWritingCpmFolder_CoversTheFilesItReaches_AndNoOthers()
    {
        string root = Directory.CreateTempSubdirectory("wpfapp4-reach-").FullName;
        try
        {
            string user = Directory.CreateDirectory(Path.Combine(root, "USER01")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(root, "games")).FullName;
            string inRoot = Touch(root);
            string inUser = Touch(user);
            string inOther = Touch(other);
            using Holder cpm = new();
            using Holder drive = new();
            cpm.Media.Add(new MediaUse("a", root, Writable: true));

            Assert.True(MediaLocks.IsTaken(drive, "d", inRoot, writable: false));
            Assert.True(MediaLocks.IsTaken(drive, "d", inUser, writable: false));
            Assert.True(MediaLocks.IsTaken(drive, "d", user, writable: false));
            Assert.False(MediaLocks.IsTaken(drive, "d", inOther, writable: true));
            Assert.False(MediaLocks.IsTaken(drive, "d", other, writable: true));

            // The other way round: the drive comes first.
            cpm.Media.Clear();
            drive.Media.Add(new MediaUse("d", inUser, Writable: false));
            Assert.True(MediaLocks.IsTaken(cpm, "a", root, writable: true));
            Assert.False(MediaLocks.IsTaken(cpm, "a", root, writable: false));

            // A folder only read harms nobody: a disk in it can still be written.
            drive.Media.Clear();
            cpm.Media.Add(new MediaUse("a", root, Writable: false));
            Assert.False(MediaLocks.IsTaken(drive, "d", inRoot, writable: true));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        static string Touch(string folder)
        {
            string path = Path.Combine(folder, "FILE.DSK");
            File.WriteAllBytes(path, new byte[8]);
            return path;
        }
    }

    /// <summary>A machine that only reads is refused a file another drive writes, and while it has one nobody may write it.</summary>
    [Theory]
    [InlineData("kaypro", "disk", ".dsk", 204800)]
    [InlineData("msx", "disk", ".dsk", 368640)]
    [InlineData("msx", "tape", ".cas", 64)]
    [InlineData("atari800", "disk", ".atr", 92176)]
    [InlineData("zxspectrum", "tape", ".tap", 0)]
    public void ReadingDrives_TakePart(string moduleId, string kind, string extension, int length)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
        try
        {
            File.WriteAllBytes(path, Content(extension, length));
            using ServiceProvider provider = MachineInstancesTests.BuildProvider(new MachineInstancesTests.MemorySettings());
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            MachineInstance instance = machines.Add(moduleId);
            IEmulatorRuntimeController machine = Ready(machines, instance, moduleId);
            if (moduleId == "msx" && kind == "disk")
            {
                Assert.True(((IEmulatorProfileSelector)machine).SelectProfile("cf3300-disk")); // C-BIOS has no drive
            }

            Func<bool> insert = kind == "disk" ? () => machine.InsertDisk(path) : () => machine.LoadTape(path);
            using Holder writer = new();
            writer.Media.Add(new MediaUse("w", path, Writable: true));

            Assert.False(insert(), "while another drive writes the file");

            writer.Media.Clear();
            Assert.True(insert(), "once it is free");
            Assert.True(MediaLocks.IsTaken(writer, "w", path, writable: true), "a reader holds it");
            Assert.False(MediaLocks.IsTaken(writer, "w", path, writable: false), "other readers may join");

            _ = machines.Remove(instance);
            Assert.False(MediaLocks.IsTaken(writer, "w", path, writable: true));
        }
        finally
        {
            File.Delete(path);
        }

        static byte[] Content(string extension, int length)
        {
            if (extension == ".tap")
            {
                return [3, 0, 0x00, 0x00, 0x00]; // one block: flag, no data, checksum
            }

            byte[] data = new byte[length];
            if (extension == ".cas")
            {
                new byte[] { 0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74 }.CopyTo(data, 0); // the sync header
            }

            if (extension == ".atr")
            {
                int paragraphs = (length - 16) / 16;
                (data[0], data[1], data[2], data[3], data[4]) = (0x96, 0x02, (byte)paragraphs, (byte)(paragraphs >> 8), 128);
            }

            return data;
        }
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
