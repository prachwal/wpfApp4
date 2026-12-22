using System.IO;
using WpfApp4.Modules.Cpm.Services;
using Xunit;

namespace WpfApp4.Modules.Cpm.Tests;

public sealed class CpmDirectoryTests
{
    [Fact]
    public void ConfiguredDirectoryOverridesCopyDefault()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cpm-configured-drive");
        Assert.Equal(directory, CpmEmulatorSession.DriveDirectoryFor(1, directory));
        Assert.Equal(directory + "-2", CpmEmulatorSession.DriveDirectoryFor(2, directory));
        Assert.NotEqual(CpmEmulatorSession.DriveDirectoryFor(1), CpmEmulatorSession.DriveDirectoryFor(2));
    }
}
