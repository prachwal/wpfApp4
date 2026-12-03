using System.IO;
using WpfApp4.Modules.Terminal.Services;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TerminalSetupStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-terminal-setup-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_GivesFactorySetup()
    {
        var store = new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json"));

        store.Load().Should().Be(new TerminalSetup());
    }

    [Fact]
    public void SaveThenLoad_KeepsTheChoices()
    {
        var store = new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json"));
        var setup = new TerminalSetup(Columns: 132, UnderlineCursor: true, ReverseScreen: true, BackspaceSendsDelete: false, NewLine: true);

        store.Save(setup);

        store.Load().Should().Be(setup);
    }

    [Fact]
    public void DamagedFile_GivesFactorySetup()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "terminal-setup.json");
        File.WriteAllText(path, "{ not json");

        new TerminalSetupStore(path).Load().Should().Be(new TerminalSetup());
    }

    [Fact]
    public void UnknownColumnCount_IsReplacedBy80()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "terminal-setup.json");
        File.WriteAllText(path, "{\"Columns\": 100}");

        new TerminalSetupStore(path).Load().Columns.Should().Be(80);
    }
}
