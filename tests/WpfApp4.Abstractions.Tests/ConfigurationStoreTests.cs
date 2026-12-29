using System.IO;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class ConfigurationStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-store-" + Guid.NewGuid().ToString("N"));

    private static readonly MachineConfiguration Preset = new("ibm-pc-5150", "IBM PC", "xt", []);

    private sealed class Capture : ILogger<ConfigurationStore>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(logLevel + ": " + formatter(state, exception));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            foreach (string file in Directory.GetFiles(_directory))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void MissingDirectory_GivesOnlyPresets_MarkedBuiltIn()
    {
        ConfigurationStore store = new([Preset], _directory);

        MachineConfiguration only = Assert.Single(store.All);
        Assert.True(only.BuiltIn);
        Assert.Same(only.Id, store.Find("IBM-PC-5150")!.Id);
    }

    [Fact]
    public void Save_WritesFileNamedFromId_RaisesChanged_AndFindsIt()
    {
        ConfigurationStore store = new([Preset], _directory);
        int changed = 0;
        store.Changed += () => changed++;

        store.Save(new MachineConfiguration("mine", "Mine", "xt", [new PlacedComponent("cga", "slot1")]));

        Assert.True(File.Exists(Path.Combine(_directory, "mine.json")));
        Assert.False(File.Exists(Path.Combine(_directory, "mine.json.tmp")));
        Assert.Equal(1, changed);
        MachineConfiguration found = store.Find("mine")!;
        Assert.False(found.BuiltIn);
        Assert.Equal("cga", Assert.Single(found.Components).ComponentId);

        // A new store over the same directory sees it too.
        Assert.Equal(["ibm-pc-5150", "mine"], new ConfigurationStore([Preset], _directory).All.Select(item => item.Id));
    }

    [Fact]
    public void Save_PresetId_Refused_AndBadIds_NeverReachThePath()
    {
        ConfigurationStore store = new([Preset], _directory);

        _ = Assert.Throws<InvalidOperationException>(() => store.Save(Preset with { Name = "changed" }));
        _ = Assert.Throws<ArgumentException>(() => store.Save(new MachineConfiguration(@"..\evil", "x", "xt", [])));
        _ = Assert.Throws<ArgumentException>(() => store.Save(new MachineConfiguration("Upper", "x", "xt", [])));
        _ = Assert.Throws<InvalidOperationException>(() => store.Delete("ibm-pc-5150"));
        _ = Assert.Throws<ArgumentException>(() => store.Delete(@"..\x"));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void Save_OverReadOnlyFile_IsConfigurationFileException_AndKeepsTheOldFile()
    {
        ConfigurationStore store = new([], _directory);
        store.Save(new MachineConfiguration("mine", "One", "xt", []));
        string path = Path.Combine(_directory, "mine.json");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        _ = Assert.Throws<ConfigurationFileException>(() => store.Save(new MachineConfiguration("mine", "Two", "xt", [])));

        Assert.Equal("One", ConfigurationFile.Read(path).Name);
    }

    [Fact]
    public void Save_WhenTemporaryFileIsALink_Refuses()
    {
        _ = Directory.CreateDirectory(_directory);
        string outside = Path.Combine(Path.GetTempPath(), "wpfapp4-outside-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(outside, "untouched");
        try
        {
            try
            {
                File.CreateSymbolicLink(Path.Combine(_directory, "mine.json.tmp"), outside);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                return; // symbolic links need a privilege on this machine
            }

            ConfigurationStore store = new([], _directory);

            _ = Assert.Throws<IOException>(() => store.Save(new MachineConfiguration("mine", "x", "xt", [])));
            Assert.Equal("untouched", File.ReadAllText(outside));
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void CorruptFile_IsSkippedAndLogged_OthersStillLoad()
    {
        _ = Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "broken.json"), "{ not json");
        File.WriteAllText(Path.Combine(_directory, "other.json"), ConfigurationFile.Serialize(new MachineConfiguration("renamed", "x", "xt", [])));
        File.WriteAllText(Path.Combine(_directory, "good.json"), ConfigurationFile.Serialize(new MachineConfiguration("good", "Good", "xt", [])));
        File.WriteAllText(Path.Combine(_directory, "ibm-pc-5150.json"), ConfigurationFile.Serialize(new MachineConfiguration("ibm-pc-5150", "Fake", "xt", [])));
        Capture log = new();

        ConfigurationStore store = new([Preset], _directory, log);

        Assert.Equal(["ibm-pc-5150", "good"], store.All.Select(item => item.Id));
        Assert.Equal("IBM PC", store.Find("ibm-pc-5150")!.Name);
        Assert.Equal(3, log.Messages.Count);
        Assert.Contains(log.Messages, message => message.Contains("broken.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Delete_RemovesTheFile_AndRaisesChanged_MissingIsQuiet()
    {
        ConfigurationStore store = new([], _directory);
        store.Save(new MachineConfiguration("mine", "x", "xt", []));
        int changed = 0;
        store.Changed += () => changed++;

        store.Delete("mine");
        store.Delete("mine");

        Assert.Empty(store.All);
        Assert.False(File.Exists(Path.Combine(_directory, "mine.json")));
        Assert.Equal(2, changed);
    }

    [Fact]
    public void NewId_MakesASlug_AndNumbersACollision()
    {
        ConfigurationStore store = new([Preset], _directory);

        Assert.Equal("my-xt-1", store.NewId("My  XT #1!"));
        Assert.Equal("configuration", store.NewId("???"));
        Assert.Equal("ibm-pc-5150-2", store.NewId("IBM PC 5150"));
        store.Save(new MachineConfiguration("ibm-pc-5150-2", "x", "xt", []));
        Assert.Equal("ibm-pc-5150-3", store.NewId("IBM PC 5150"));
        Assert.True(ConfigurationFile.IsValidIdentifier(store.NewId(new string('a', 200))));
    }

    [Fact]
    public void ResolveForCatalog_SaveUserProfile_AndResetOverride_HandleBuiltInModifiedAndCustom()
    {
        ConfigurationCatalog catalog = new("pc",
            [new BoardSpec("xt", "XT", [], [], 0, [], 0)],
            [],
            [],
            [Preset with { BuiltIn = true }]);
        ConfigurationStore store = new([Preset], _directory);
        int changed = 0;
        store.Changed += () => changed++;

        // Initially only the clean built-in preset.
        ResolvedProfile initial = Assert.Single(store.ResolveForCatalog(catalog));
        Assert.Equal(ProfileOrigin.BuiltIn, initial.Origin);
        Assert.Equal("IBM PC", initial.Configuration.Name);
        Assert.Equal("ibm-pc-5150", initial.BuiltInTemplate!.Id);

        // Save an override for the built-in preset and a custom profile, plus an unrelated board file.
        store.SaveUserProfile(Preset with { Name = "Custom IBM PC" });
        store.SaveUserProfile(new MachineConfiguration("my-xt", "My XT", "xt", []));
        store.SaveUserProfile(new MachineConfiguration("other-board", "Other", "amiga", []));
        Assert.Equal(3, changed);

        IReadOnlyList<ResolvedProfile> resolved = store.ResolveForCatalog(catalog);
        Assert.Equal(2, resolved.Count);
        Assert.Equal(ProfileOrigin.ModifiedBuiltIn, resolved[0].Origin);
        Assert.Equal("Custom IBM PC", resolved[0].Configuration.Name);
        Assert.Equal("IBM PC", resolved[0].BuiltInTemplate!.Name);
        Assert.Equal(ProfileOrigin.Custom, resolved[1].Origin);
        Assert.Equal("my-xt", resolved[1].Configuration.Id);
        Assert.Null(resolved[1].BuiltInTemplate);

        // Resetting the override removes it and restores the clean built-in template.
        Assert.True(store.ResetOverride("ibm-pc-5150"));
        Assert.Equal(4, changed);
        Assert.False(store.ResetOverride("ibm-pc-5150"));
        Assert.Equal(4, changed);

        IReadOnlyList<ResolvedProfile> afterReset = store.ResolveForCatalog(catalog);
        Assert.Equal(ProfileOrigin.BuiltIn, afterReset[0].Origin);
        Assert.Equal("IBM PC", afterReset[0].Configuration.Name);
        Assert.Equal(ProfileOrigin.Custom, afterReset[1].Origin);
    }
}
