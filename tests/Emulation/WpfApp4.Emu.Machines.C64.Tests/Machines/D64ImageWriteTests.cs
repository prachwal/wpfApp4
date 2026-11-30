using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class D64ImageWriteTests
{
    // Track 18 sector 1 is the first directory sector: 357 sectors on tracks 1-17 come before it.
    private const int FirstDirectoryEntry = (357 + 1) * D64Image.SectorSize;

    /// <summary>
    /// A replace must not trust the block count stored in the directory entry. With a count that is too high, the old file was
    /// deleted in memory before DISK FULL was raised, so the failed write destroyed it.
    /// </summary>
    [Fact]
    public void FailedReplaceKeepsTheOldFileWhenTheDirectoryBlockCountIsWrong()
    {
        var image = D64Image.CreateBlank();
        image.WriteFile("A", [0x01, 0x08, 0xAA], D64Image.FileType.Prg);
        image.WriteFile("FILL", new byte[image.FreeBlocks() * 254], D64Image.FileType.Seq);
        Assert.Equal(0, image.FreeBlocks());

        var bytes = image.ToBytes();
        bytes[FirstDirectoryEntry + 30] = 0xFF; // block count of "A": 65 535
        bytes[FirstDirectoryEntry + 31] = 0xFF;
        var damaged = new D64Image(bytes);

        Assert.Throws<IOException>(() => damaged.WriteFile("A", new byte[2 * 254], D64Image.FileType.Prg, replace: true));
        var survivor = Assert.Single(damaged.DirectoryEntries(), entry => System.Text.Encoding.ASCII.GetString(entry.Name) == "A");
        Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, damaged.ReadFile(survivor));
    }

    /// <summary>
    /// When no directory entry is free, the write must fail before it allocates blocks or writes data. Otherwise the image keeps
    /// the blocks and the data of a file that was never stored.
    /// </summary>
    [Fact]
    public void DirectoryFullWriteLeavesTheImageUnchanged()
    {
        var image = D64Image.CreateBlank();
        for (var i = 0; i < 144; i++) image.WriteFile($"F{i:000}", [1], D64Image.FileType.Seq); // 18 directory sectors x 8 entries
        var before = image.ToBytes();
        var freeBefore = image.FreeBlocks();

        Assert.Throws<IOException>(() => image.WriteFile("LAST", [1, 2, 3], D64Image.FileType.Seq));

        Assert.Equal(freeBefore, image.FreeBlocks());
        Assert.Equal(before, image.ToBytes());
    }

    /// <summary>
    /// Save writes through a temporary file beside the image. Once the move succeeds, the folder must hold only the image.
    /// (A failed write keeps the old image with or without the temporary file, so this pins the normal path only.)
    /// </summary>
    [Fact]
    public void SaveReplacesTheImageWithoutLeavingATemporaryFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"cbm-save-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "disk.d64");
            D64Image.CreateBlank().Save(path);
            var image = D64Image.Open(path);
            image.WriteFile("NEW", [1, 2, 3], D64Image.FileType.Seq);

            image.Save(path);

            Assert.Equal(["disk.d64"], Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).ToArray());
            Assert.Single(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The swap must keep what belongs to the user's file, not take what the temporary file was born with.</summary>
    [Fact]
    public void SaveKeepsTheAttributesAndCreationTimeOfTheImage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-attr-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var created = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            File.SetCreationTimeUtc(path, created);
            File.SetAttributes(path, FileAttributes.Hidden);
            var image = D64Image.Open(path);
            image.WriteFile("NEW", [1, 2, 3], D64Image.FileType.Seq);

            image.Save(path);

            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
            Assert.Equal(created, File.GetCreationTimeUtc(path));
            Assert.Single(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
        }
    }

    [SymbolicLinkFact]
    public void SaveThroughASymbolicLinkWritesTheTargetAndKeepsTheLink()
    {
        var folder = Directory.CreateTempSubdirectory("cbm-link-").FullName;
        try
        {
            var target = Path.Combine(folder, "real.d64");
            var link = Path.Combine(folder, "link.d64");
            D64Image.CreateBlank().Save(target);
            File.CreateSymbolicLink(link, target);
            var image = D64Image.Open(link);
            image.WriteFile("NEW", [1, 2, 3], D64Image.FileType.Seq);

            image.Save(link);

            Assert.Equal(target, new FileInfo(link).LinkTarget);
            Assert.Single(D64Image.Open(target).DirectoryEntries());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>Windows creates symbolic links only with Developer Mode or elevation; without it the test is skipped.</summary>
public sealed class SymbolicLinkFactAttribute : FactAttribute
{
    public SymbolicLinkFactAttribute()
    {
        var folder = Directory.CreateTempSubdirectory("cbm-link-probe-").FullName;
        try { File.CreateSymbolicLink(Path.Combine(folder, "link"), Path.Combine(folder, "target")); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Skip = "Symbolic links need Developer Mode or elevation."; }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
