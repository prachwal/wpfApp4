using System.IO;
using WpfApp4.Modules.ZxSpectrum.Services;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxRecoveryPathTests
{
    [Fact]
    public void SameCartridgeNameInTheSameSecond_GetsAnotherFile()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            DateTime time = new(2026, 11, 30, 12, 0, 0);
            List<string> names = [];
            for (int i = 0; i < 3; i++)
            {
                string path = ZxSpectrumEmulatorSession.FreeRecoveryPath(folder, "game.mdr", time);
                File.WriteAllText(path, "copy");
                names.Add(Path.GetFileName(path));
            }

            Assert.Equal(
                ["20261130-120000-game.mdr", "20261130-120000-2-game.mdr", "20261130-120000-3-game.mdr"],
                names);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
