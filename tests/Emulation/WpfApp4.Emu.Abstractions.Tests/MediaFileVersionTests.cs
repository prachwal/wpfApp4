using System.IO;
using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class MediaFileVersionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("media-version").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string File_(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void UnchangedFile_IsWrittenInPlace()
    {
        string path = File_("disk.img", "one");
        MediaFileVersion version = MediaFileVersion.Of(path);

        Assert.Equal(path, version.PathToWrite(path));
    }

    [Fact]
    public void AfterOwnWrite_TheSameFileStaysTheTarget()
    {
        string path = File_("disk.img", "one");
        MediaFileVersion version = MediaFileVersion.Of(path);

        // The drive writes the file itself and reports it; the next write must not see a change.
        System.IO.File.WriteAllText(path, "two");
        version.Wrote(path, path);

        Assert.Equal(path, version.PathToWrite(path));
    }

    [Fact]
    public void ChangedOutside_GetsAConflictFileBesideIt()
    {
        string path = File_("disk.img", "one");
        MediaFileVersion version = MediaFileVersion.Of(path);

        System.IO.File.WriteAllText(path, "changed by someone else, longer");
        string target = version.PathToWrite(path);

        Assert.NotEqual(path, target);
        Assert.Contains(".conflict-", Path.GetFileName(target), StringComparison.Ordinal);
        Assert.Equal(".img", Path.GetExtension(target));
        Assert.Equal("changed by someone else, longer", System.IO.File.ReadAllText(path));
    }

    [Fact]
    public void DeletedFile_IsWrittenAgain()
    {
        string path = File_("disk.img", "one");
        MediaFileVersion version = MediaFileVersion.Of(path);
        System.IO.File.Delete(path);

        Assert.Equal(path, version.PathToWrite(path));
    }
}
