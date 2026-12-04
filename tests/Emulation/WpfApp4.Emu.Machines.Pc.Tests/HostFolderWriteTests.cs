using System.Diagnostics;
using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>T17.13 stage B: what the guest writes reaches the host folder, and nothing else is touched.</summary>
public sealed class HostFolderWriteTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory("wpfapp4-hostwrite-").FullName;
    private readonly string _root;
    private readonly string _sentinel;

    public HostFolderWriteTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_base, "shared")).FullName;
        _sentinel = Directory.CreateDirectory(Path.Combine(_base, "outside")).FullName;
        File.WriteAllText(Path.Combine(_sentinel, "keep.txt"), "untouched");
    }

    public void Dispose()
    {
        foreach (string junction in Directory.EnumerateDirectories(_base, "*", SearchOption.AllDirectories).Where(d => new DirectoryInfo(d).LinkTarget is not null))
        {
            Directory.Delete(junction);
        }

        Directory.Delete(_base, recursive: true);
    }

    private static byte[] Bytes(int length, int seed)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private string Host(string relative) => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

    private void AssertOutsideUntouched()
    {
        Assert.Equal(["keep.txt"], Directory.GetFileSystemEntries(_sentinel).Select(p => Path.GetFileName(p)!).ToArray());
        Assert.Equal("untouched", File.ReadAllText(Path.Combine(_sentinel, "keep.txt")));
        Assert.Equal(["shared", "outside"], Directory.GetDirectories(_base).Select(p => Path.GetFileName(p)!).OrderByDescending(n => n).ToArray());
    }

    [Fact]
    public void AGuestWrite_NeverTouchesTheHostBeforeAFlush()
    {
        File.WriteAllText(Host("a.txt"), "host");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);

        Assert.True(guest.Create("NEW.TXT", Bytes(700, 1)));

        Assert.False(File.Exists(Host("NEW.TXT")));
        Assert.True(image.HasPendingWrites);
    }

    [Fact]
    public void ANewGuestFile_AndAFolder_ArriveWithTheirContent()
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        byte[] big = Bytes(9000, 2);

        guest.Mkdir("SUB");
        guest.Create("SUB/BIG.DAT", big);
        guest.Create("EMPTY.TXT", []);
        FolderFlushResult result = image.Flush(force: true);

        Assert.Empty(result.Errors);
        Assert.Equal(big, File.ReadAllBytes(Host("SUB/BIG.DAT")));
        Assert.Empty(File.ReadAllBytes(Host("EMPTY.TXT")));
        Assert.False(image.HasPendingWrites);
        AssertOutsideUntouched();
    }

    [Fact]
    public void ChangingAnExistingFile_KeepsItsLongHostName()
    {
        File.WriteAllText(Host("Long File Name.data"), "old");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        byte[] replacement = Bytes(1500, 3);

        guest.Delete("LONGFILE.DAT");
        guest.Create("LONGFILE.DAT", replacement);
        FolderFlushResult result = image.Flush(force: true);

        Assert.Empty(result.Errors);
        Assert.Equal(replacement, File.ReadAllBytes(Host("Long File Name.data")));
        Assert.Equal(["Long File Name.data"], Directory.GetFiles(_root).Select(p => Path.GetFileName(p)!).ToArray());
    }

    [Fact]
    public void AFileTheHostChangedMeanwhile_IsNotOverwritten_TheGuestVersionGoesBeside()
    {
        File.WriteAllText(Host("report.txt"), "original");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        List<(string, string)> notified = [];
        void OnChanged(string changed, string written) => notified.Add((changed, written));
        MediaFileVersion.ChangedOutside += OnChanged;
        try
        {
            GuestFat guest = new(image);
            File.WriteAllText(Host("report.txt"), "edited on the host, longer");
            guest.Delete("REPORT.TXT");
            byte[] mine = Bytes(300, 4);
            guest.Create("REPORT.TXT", mine);

            FolderFlushResult result = image.Flush(force: true);

            Assert.Empty(result.Errors);
            Assert.Equal("edited on the host, longer", File.ReadAllText(Host("report.txt")));
            (string original, string written) = Assert.Single(result.Conflicts);
            Assert.Equal(Host("report.txt"), original);
            Assert.Contains(".conflict-", written, StringComparison.Ordinal);
            Assert.Equal(mine, File.ReadAllBytes(written));
            Assert.Contains(notified, n => n.Item2 == written);
        }
        finally
        {
            MediaFileVersion.ChangedOutside -= OnChanged;
        }
    }

    [Fact]
    public void WhatTheGuestDeletes_GoesToTheDeletedFolder_NotAwayForGood()
    {
        File.WriteAllText(Host("gone.txt"), "precious");
        Directory.CreateDirectory(Host("dir"));
        File.WriteAllText(Host("dir/inner.txt"), "inside");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);

        guest.Delete("GONE.TXT");
        guest.Delete("DIR");
        FolderFlushResult result = image.Flush(force: true);

        Assert.Empty(result.Errors);
        Assert.False(File.Exists(Host("gone.txt")));
        Assert.False(Directory.Exists(Host("dir")));
        string bin = Host(FolderDiskImage.DeletedFolderName);
        Assert.Contains(Directory.GetFiles(bin), f => File.ReadAllText(f) == "precious");
        Assert.Contains(Directory.GetFiles(bin, "inner.txt", SearchOption.AllDirectories), f => File.ReadAllText(f) == "inside");
        Assert.Equal(2, result.Deleted.Count);
        AssertOutsideUntouched();
    }

    [Fact]
    public void ARenameByTheGuest_RenamesTheHostFile_AndAReusedClusterIsNotARename()
    {
        File.WriteAllText(Host("Some Long Name.txt"), "content");
        File.WriteAllText(Host("victim.txt"), "must survive");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);

        guest.Rename("SOMELONG.TXT", "SHORT.TXT");
        _ = image.Flush(force: true);

        Assert.Equal("content", File.ReadAllText(Host("SHORT.TXT")));
        Assert.False(File.Exists(Host("Some Long Name.txt")));

        // delete a file and write another one that takes its cluster: the old content is kept in .deleted
        guest.Delete("VICTIM.TXT");
        guest.Create("OTHER.TXT", Bytes(100, 5));
        FolderFlushResult result = image.Flush(force: true);

        Assert.Empty(result.Errors);
        Assert.Contains(Directory.GetFiles(Host(FolderDiskImage.DeletedFolderName)), f => File.ReadAllText(f) == "must survive");
        Assert.Equal(Bytes(100, 5), File.ReadAllBytes(Host("OTHER.TXT")));
    }

    [Fact]
    public void ABackgroundFlush_WaitsUntilTheGuestHasStoppedWriting()
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        guest.Create("LATE.TXT", Bytes(10, 6));

        Assert.Equal(0, image.Flush(force: false).Changes);
        Assert.False(File.Exists(Host("LATE.TXT")));
        Thread.Sleep(FolderDiskImage.QuietMilliseconds + 150);

        Assert.Equal(1, image.Flush(force: false).Changes);
        Assert.True(File.Exists(Host("LATE.TXT")));
    }

    [Fact]
    public void ClosingTheImage_WritesWhatIsPending()
    {
        FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        byte[] data = Bytes(2000, 7);
        guest.Create("SAVED.DAT", data);

        image.Dispose(); // an eject, a reset, a closed machine

        Assert.Equal(data, File.ReadAllBytes(Host("SAVED.DAT")));
        Assert.Equal(0, image.Flush(force: true).Changes); // a closed image does nothing more
    }

    [Fact]
    public void ARecordedFlush_ReportsToTheOwner()
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        FolderFlushResult? seen = null;
        image.Flushed += r => seen = r;
        new GuestFat(image).Create("X.TXT", Bytes(5, 8));

        _ = image.Flush(force: true);

        Assert.Equal(1, seen?.Changes);
    }

    [Fact]
    public void AFolderTurnedIntoALinkOutside_IsNotFollowedWhenTheGuestWrites()
    {
        Directory.CreateDirectory(Host("sub"));
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        Directory.Delete(Host("sub"));
        Mklink(Host("sub"), _sentinel); // swapped on the host after the image was built

        guest.Create("SUB/LEAK.TXT", Bytes(50, 9));
        FolderFlushResult result = image.Flush(force: true);

        Assert.NotEmpty(result.Errors);
        Assert.False(File.Exists(Path.Combine(_sentinel, "LEAK.TXT")));
        Assert.True(image.HasPendingWrites); // kept for the next try
        Assert.Equal(["keep.txt"], Directory.GetFiles(_sentinel).Select(p => Path.GetFileName(p)!).ToArray());
    }

    [Fact]
    public void ALinkAtTheTarget_IsNeverWrittenThrough()
    {
        File.WriteAllText(Host("file.txt"), "host");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        File.Delete(Host("file.txt"));
        Mklink(Host("file.txt"), _sentinel);

        guest.Delete("FILE.TXT");
        guest.Create("FILE.TXT", Bytes(50, 10));
        FolderFlushResult result = image.Flush(force: true);

        Assert.NotEmpty(result.Errors);
        Assert.Equal(["keep.txt"], Directory.GetFiles(_sentinel).Select(p => Path.GetFileName(p)!).ToArray());
    }

    [Fact]
    public void ADiskLayoutChangedByTheGuest_WritesNothing()
    {
        File.WriteAllText(Host("a.txt"), "a");
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        byte[] boot = new byte[512];
        image.ReadSector(17, boot);
        boot[13] ^= 0x10; // another cluster size: a format by the guest
        image.WriteSector(17, boot);
        new GuestFat(image).Create("B.TXT", Bytes(10, 11));

        FolderFlushResult result = image.Flush(force: true);

        Assert.NotEmpty(result.Errors);
        Assert.False(File.Exists(Host("B.TXT")));
        Assert.Equal("a", File.ReadAllText(Host("a.txt")));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("NUL.TXT")]
    [InlineData("COM1")]
    public void ADeviceNameFromTheGuest_IsNotCreatedOnTheHost(string name)
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        new GuestFat(image).Create(name, Bytes(10, 12));

        FolderFlushResult result = image.Flush(force: true);

        Assert.NotEmpty(result.Errors);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void AFullDisk_IsTheGuestsError_NotTheHosts()
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        int free = guest.FreeClusters;

        Assert.False(guest.Create("HUGE.BIN", new byte[(free + 5) * 512]));
        Assert.True(guest.Create("FITS.BIN", new byte[(free - 1) * 512]));

        FolderFlushResult result = image.Flush(force: true);

        Assert.Empty(result.Errors);
        Assert.False(File.Exists(Host("HUGE.BIN")));
        Assert.Equal((free - 1) * 512L, new FileInfo(Host("FITS.BIN")).Length);
    }

    [Fact]
    public void AReadOnlyImage_RefusesWrites()
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root);

        Assert.Throws<InvalidOperationException>(() => image.WriteSector(40, new byte[512]));
        Assert.Equal(0, image.Flush(force: true).Changes);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomGuestOperations_LeaveTheFolderAsTheGuestSeesIt_AndNothingOutside(int seed)
    {
        using FolderDiskImage image = FolderDiskImage.Build(_root, writable: true);
        GuestFat guest = new(image);
        Random random = new(seed);
        Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> dirs = new(StringComparer.OrdinalIgnoreCase);
        string[] dirNames = ["D0", "D1"];
        string[] fileNames = ["F0.TXT", "F1.TXT", "F2.DAT", "F3", "F4.BIN"];

        string RandomDir()
        {
            string[] choices = ["", .. dirs.Where(d => !d.Contains('/'))];
            return choices[random.Next(choices.Length)];
        }

        static string Join(string dir, string name) => dir.Length == 0 ? name : dir + "/" + name;

        for (int step = 0; step < 60; step++)
        {
            switch (random.Next(6))
            {
                case 0 or 1: // create or overwrite a file
                    {
                        string path = Join(RandomDir(), fileNames[random.Next(fileNames.Length)]);
                        byte[] data = Bytes(random.Next(4) == 0 ? 0 : random.Next(1, 3500), random.Next());
                        if (files.ContainsKey(path))
                        {
                            guest.Delete(path);
                            _ = files.Remove(path);
                        }

                        if (guest.Create(path, data))
                        {
                            files[path] = data;
                        }

                        break;
                    }

                case 2: // delete a file
                    if (files.Count > 0)
                    {
                        string path = files.Keys.ElementAt(random.Next(files.Count));
                        guest.Delete(path);
                        _ = files.Remove(path);
                    }

                    break;
                case 3: // make a folder
                    {
                        string name = dirNames[random.Next(dirNames.Length)];
                        if (dirs.Add(name))
                        {
                            guest.Mkdir(name);
                        }

                        break;
                    }

                case 4: // remove a folder with what is in it
                    if (dirs.Count > 0)
                    {
                        string name = dirs.ElementAt(random.Next(dirs.Count));
                        guest.Delete(name);
                        _ = dirs.Remove(name);
                        foreach (string inside in files.Keys.Where(k => k.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase)).ToArray())
                        {
                            _ = files.Remove(inside);
                        }
                    }

                    break;
                default: // rename a file inside its folder
                    if (files.Count > 0)
                    {
                        string path = files.Keys.ElementAt(random.Next(files.Count));
                        string dir = path.Contains('/') ? path[..path.LastIndexOf('/')] : string.Empty;
                        string target = Join(dir, "R" + random.Next(4) + ".REN");
                        if (!files.ContainsKey(target))
                        {
                            guest.Rename(path, target[(target.LastIndexOf('/') + 1)..]);
                            files[target] = files[path];
                            _ = files.Remove(path);
                        }
                    }

                    break;
            }

            if (step % 9 == 8)
            {
                AssertFolderIs(image, files, dirs);
            }
        }

        AssertFolderIs(image, files, dirs);
        AssertOutsideUntouched();
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 40)];

    private void AssertFolderIs(FolderDiskImage image, Dictionary<string, byte[]> files, HashSet<string> dirs)
    {
        FolderFlushResult result = image.Flush(force: true);
        Assert.Empty(result.Errors);
        Dictionary<string, byte[]> hostFiles = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> hostDirs = new(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(_root, entry).Replace('\\', '/');
            if (relative.StartsWith(FolderDiskImage.DeletedFolderName, StringComparison.Ordinal) || relative.Contains(".conflict-", StringComparison.Ordinal))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                _ = hostDirs.Add(relative);
            }
            else
            {
                hostFiles[relative] = File.ReadAllBytes(entry);
            }
        }

        Assert.Equal(dirs.Order(StringComparer.OrdinalIgnoreCase), hostDirs.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(files.Keys.Order(StringComparer.OrdinalIgnoreCase), hostFiles.Keys.Order(StringComparer.OrdinalIgnoreCase));
        foreach ((string path, byte[] data) in files)
        {
            Assert.Equal(data, hostFiles[path]);
        }
    }

    private static void Mklink(string link, string target)
    {
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
