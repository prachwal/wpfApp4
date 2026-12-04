using System.Diagnostics;
using System.IO;
using System.Text;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>T17.13 stage A: the path policy and the read-only FAT16 image of a host folder.</summary>
public sealed class HostFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfapp4-hostfolder-").FullName;

    public void Dispose()
    {
        foreach (string junction in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories).Where(d => new DirectoryInfo(d).LinkTarget is not null))
        {
            Directory.Delete(junction); // the link only, never what it points to
        }

        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("..\\x")]
    [InlineData("a/../../x")]
    [InlineData("a/..")]
    [InlineData("C:\\Windows")]
    [InlineData("C:x")]
    [InlineData("\\\\server\\share")]
    [InlineData("/etc")]
    [InlineData("\\x")]
    [InlineData("a//b")]
    [InlineData("a/./b")]
    [InlineData("bad|name")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("a?b")]
    public void Resolve_RefusesWhatCouldLeaveTheImageDirectory(string path)
    {
        Assert.Throws<HostFolderException>(() => HostFolderPolicy.Resolve(_root, path));
    }

    [Fact]
    public void Resolve_AcceptsARelativePathBelowTheRoot_WhetherItExistsOrNot()
    {
        string expected = Path.Combine(Path.GetFullPath(_root), "generic-pc-386", "shared");

        Assert.Equal(expected, HostFolderPolicy.Resolve(_root, "generic-pc-386/shared"));
        Assert.Equal(expected, HostFolderPolicy.Resolve(_root + Path.DirectorySeparatorChar, "generic-pc-386\\shared"));
    }

    [Fact]
    public void Resolve_RefusesALinkThatLeadsOutside_AndAcceptsOneThatStaysInside()
    {
        string outside = Directory.CreateTempSubdirectory("wpfapp4-outside-").FullName;
        try
        {
            string inside = Directory.CreateDirectory(Path.Combine(_root, "real")).FullName;
            Mklink(Path.Combine(_root, "escape"), outside);
            Mklink(Path.Combine(_root, "stay"), inside);

            Assert.Throws<HostFolderException>(() => HostFolderPolicy.Resolve(_root, "escape"));
            Assert.Throws<HostFolderException>(() => HostFolderPolicy.Resolve(_root, "escape/deeper"));
            Assert.Equal(Path.Combine(Path.GetFullPath(_root), "stay"), HostFolderPolicy.Resolve(_root, "stay"));
        }
        finally
        {
            Directory.Delete(Path.Combine(_root, "escape"));
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Image_ShowsFilesAndFoldersAsFat16WithShortNames()
    {
        byte[] big = Pattern(5000, 7);
        File.WriteAllText(Path.Combine(_root, "readme.txt"), "hello");
        File.WriteAllBytes(Path.Combine(_root, "Long File Name.data"), big);
        File.WriteAllText(Path.Combine(_root, "longfilename1.txt"), "one");
        File.WriteAllText(Path.Combine(_root, "longfilename2.txt"), "two");
        File.WriteAllBytes(Path.Combine(_root, "empty.bin"), []);
        string docs = Directory.CreateDirectory(Path.Combine(_root, "Docs")).FullName;
        File.WriteAllText(Path.Combine(docs, "a.txt"), "deep");

        using FolderDiskImage image = FolderDiskImage.Build(_root);
        Dictionary<string, byte[]> files = ReadAll(image);

        Assert.Equal("hello", Encoding.ASCII.GetString(files["README.TXT"]));
        Assert.Equal(big, files["LONGFILE.DAT"]);
        Assert.Equal("one", Encoding.ASCII.GetString(files["LONGFILE.TXT"]));
        Assert.Equal("two", Encoding.ASCII.GetString(files["LONGFI~1.TXT"]));
        Assert.Empty(files["EMPTY.BIN"]);
        Assert.Equal("deep", Encoding.ASCII.GetString(files["DOCS/A.TXT"]));
        Assert.False(image.IsWritable);
        Assert.Throws<InvalidOperationException>(() => image.WriteSector(0, new byte[512]));
    }

    [Fact]
    public void Image_HasAGeometryOfTheAtBiosTable_AndAValidPartition()
    {
        File.WriteAllText(Path.Combine(_root, "x.txt"), "x");

        using FolderDiskImage image = FolderDiskImage.Build(_root);

        Assert.Equal(17, image.SectorsPerTrack);
        Assert.Equal(image.FixedDiskType, AtFixedDiskTypes.TypeFor(image.Cylinders, image.Heads, image.SectorsPerTrack));
        Assert.InRange(image.FixedDiskType, 1, 14);
        byte[] mbr = new byte[512];
        image.ReadSector(0, mbr);
        Assert.Equal(0x55, mbr[510]);
        Assert.Equal(0xAA, mbr[511]);
        Assert.Equal(0x04, mbr[0x1BE + 4]); // FAT16 below 32 MB
    }

    [Fact]
    public void Image_DoesNotFollowLinks_SoNothingOutsideTheFolderAppears()
    {
        string outside = Directory.CreateTempSubdirectory("wpfapp4-secret-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "private");
            File.WriteAllText(Path.Combine(_root, "ok.txt"), "ok");
            Mklink(Path.Combine(_root, "link"), outside);

            using FolderDiskImage image = FolderDiskImage.Build(_root);
            Dictionary<string, byte[]> files = ReadAll(image);

            Assert.Equal(["OK.TXT"], files.Keys.ToArray());
        }
        finally
        {
            Directory.Delete(Path.Combine(_root, "link"));
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Image_RefusesATooBigFolder()
    {
        using (FileStream stream = File.Create(Path.Combine(_root, "huge.bin")))
        {
            stream.SetLength(200L * 1024 * 1024);
        }

        Assert.Throws<HostFolderException>(() => FolderDiskImage.Build(_root));
    }

    [Fact]
    public void Image_RefusesMoreThanTheRootDirectoryHolds()
    {
        for (int i = 0; i < 520; i++)
        {
            File.WriteAllBytes(Path.Combine(_root, $"f{i}.t"), []);
        }

        Assert.Throws<HostFolderException>(() => FolderDiskImage.Build(_root));
    }

    [Fact]
    public void Image_ReadsTheFileWhenItChangedOnTheHost_WithoutFailing()
    {
        string file = Path.Combine(_root, "shrinks.bin");
        File.WriteAllBytes(file, Pattern(3000, 1));
        using FolderDiskImage image = FolderDiskImage.Build(_root);
        File.WriteAllBytes(file, Pattern(10, 1));

        Dictionary<string, byte[]> files = ReadAll(image);

        Assert.Equal(3000, files["SHRINKS.BIN"].Length); // the layout is a snapshot; the missing tail reads as zeros
        Assert.Equal(Pattern(10, 1), files["SHRINKS.BIN"][..10]);
        Assert.All(files["SHRINKS.BIN"][10..], b => Assert.Equal(0, b));
    }

    private static byte[] Pattern(int length, int seed)
    {
        byte[] bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 31) + seed);
        }

        return bytes;
    }

    private static void Mklink(string link, string target)
    {
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>An independent FAT16 reader: MBR, boot sector, root directory, subdirectories, cluster chains.</summary>
    private static Dictionary<string, byte[]> ReadAll(FolderDiskImage image)
    {
        byte[] Sector(long lba)
        {
            byte[] buffer = new byte[512];
            image.ReadSector(lba, buffer);
            return buffer;
        }

        byte[] mbr = Sector(0);
        long start = BitConverter.ToUInt32(mbr, 0x1BE + 8);
        byte[] boot = Sector(start);
        Assert.Equal(512, BitConverter.ToUInt16(boot, 11));
        int spc = boot[13];
        int reserved = BitConverter.ToUInt16(boot, 14);
        int fats = boot[16];
        int rootEntries = BitConverter.ToUInt16(boot, 17);
        int fatSize = BitConverter.ToUInt16(boot, 22);
        long fatStart = start + reserved;
        long rootStart = fatStart + ((long)fats * fatSize);
        int rootSectors = rootEntries * 32 / 512;
        long dataStart = rootStart + rootSectors;
        byte[] fat = new byte[fatSize * 512];
        for (int i = 0; i < fatSize; i++)
        {
            Sector(fatStart + i).CopyTo(fat, i * 512);
        }

        byte[] Chain(int cluster)
        {
            List<byte> bytes = [];
            while (cluster is >= 2 and < 0xFFF0)
            {
                for (int s = 0; s < spc; s++)
                {
                    bytes.AddRange(Sector(dataStart + ((long)(cluster - 2) * spc) + s));
                }

                cluster = BitConverter.ToUInt16(fat, cluster * 2);
            }

            return [.. bytes];
        }

        Dictionary<string, byte[]> result = [];
        void Walk(byte[] area, string prefix)
        {
            for (int offset = 0; offset + 32 <= area.Length && area[offset] != 0; offset += 32)
            {
                if (area[offset] == 0xE5 || area[offset] == (byte)'.')
                {
                    continue;
                }

                string name = Encoding.ASCII.GetString(area, offset, 8).TrimEnd();
                string extension = Encoding.ASCII.GetString(area, offset + 8, 3).TrimEnd();
                string full = prefix + name + (extension.Length > 0 ? "." + extension : string.Empty);
                int cluster = BitConverter.ToUInt16(area, offset + 26);
                uint size = BitConverter.ToUInt32(area, offset + 28);
                if ((area[offset + 11] & 0x10) != 0)
                {
                    Walk(Chain(cluster), full + "/");
                }
                else
                {
                    result[full] = cluster == 0 ? [] : Chain(cluster)[..(int)size];
                }
            }
        }

        byte[] root = new byte[rootSectors * 512];
        for (int i = 0; i < rootSectors; i++)
        {
            Sector(rootStart + i).CopyTo(root, i * 512);
        }

        Walk(root, string.Empty);
        return result;
    }
}
