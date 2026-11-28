using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxErrorLocalizationTests
{
    private static string Root()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WpfApp4.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private static Dictionary<string, string> Strings(string fileName) =>
        XDocument.Load(Path.Combine(Root(), "src", "WpfApp4", "Resources", fileName)).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static string Placeholders(string value) =>
        string.Join(",", Regex.Matches(value, @"\{\d+\}").Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));

    [Fact]
    public void EveryErrorKeyUsedByTheModule_ExistsInBothLanguages_WithTheSamePlaceholders()
    {
        string module = Path.Combine(Root(), "src", "Modules", "WpfApp4.Modules.ZxSpectrum");
        string[] used =
        [
            .. Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .SelectMany(path => Regex.Matches(File.ReadAllText(path), "\"(Zx_Error\\w+|Zx_RomMissingBadge)\"").Select(m => m.Groups[1].Value))
                .Distinct().Order(StringComparer.Ordinal)
        ];
        Dictionary<string, string> english = Strings("Strings.resx");
        Dictionary<string, string> polish = Strings("Strings.pl.resx");

        Assert.NotEmpty(used);
        Assert.All(used, key =>
        {
            Assert.True(english.ContainsKey(key), $"Strings.resx lacks {key}");
            Assert.True(polish.ContainsKey(key), $"Strings.pl.resx lacks {key}");
            Assert.Equal(Placeholders(english[key]), Placeholders(polish[key]));
            Assert.NotEqual(english[key], polish[key]);
        });
        Assert.Equal(used, english.Keys.Where(k => k.StartsWith("Zx_Error", StringComparison.Ordinal) || k == "Zx_RomMissingBadge").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(typeof(FileNotFoundException), "Zx_ErrorFileNotFound")]
    [InlineData(typeof(DirectoryNotFoundException), "Zx_ErrorFileNotFound")]
    [InlineData(typeof(UnauthorizedAccessException), "Zx_ErrorAccessDenied")]
    [InlineData(typeof(IOException), "Zx_ErrorFileIo")]
    [InlineData(typeof(InvalidDataException), "Zx_ErrorBadTape")]
    [InlineData(typeof(ArgumentException), "Zx_ErrorBadTape")]
    public void Exceptions_BecomeALocalizedReason_AndKeepTheTechnicalDetail(Type type, string expectedKey)
    {
        Exception failure = (Exception)Activator.CreateInstance(type)!;

        ZxError error = ZxError.From(failure, @"C:\tapes\game.tap", "Zx_ErrorBadTape");

        Assert.Equal(expectedKey, error.Key);
        Assert.Equal(["game.tap"], error.Args);
        Assert.Equal(failure.Message, error.Detail);
    }

    [Theory]
    [InlineData("game.tap", "tape", "Zx_ErrorBadTape:game.tap")]
    [InlineData("game.sna", "state", "Zx_ErrorBadSnapshot:game.sna")]
    [InlineData("game.zxstate", "state", "Zx_ErrorBadSnapshot:game.zxstate")]
    [InlineData("game.xyz", "state", "Zx_ErrorSnapshotType:.xyz")]
    public void DamagedFiles_ShowALocalizedStatus(string fileName, string kind, string expectedStatus)
    {
        ZxSpectrumEmulatorSession session = new();
        if (!session.HasValidRoms) return;
        using ZxSpectrumViewModel vm = new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());
        Assert.True(vm.PowerOn());
        string directory = Directory.CreateTempSubdirectory("wpfapp4-zxerr-").FullName;
        try
        {
            string path = Path.Combine(directory, fileName);
            File.WriteAllBytes(path, [1, 2, 3]);

            bool ok = kind == "tape" ? vm.LoadTape(path) : vm.LoadStateFromFile(path);

            Assert.False(ok);
            Assert.Equal(expectedStatus, vm.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ATimexZ80Snapshot_IsRefusedWithItsOwnReason()
    {
        ZxSpectrumEmulatorSession session = new();
        if (!session.HasValidRoms) return;
        using ZxSpectrumViewModel vm = new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());
        Assert.True(vm.PowerOn());
        string directory = Directory.CreateTempSubdirectory("wpfapp4-zxerr-").FullName;
        try
        {
            byte[] header = new byte[87];
            header[30] = 55;
            header[34] = 128;
            string path = Path.Combine(directory, "timex.z80");
            File.WriteAllBytes(path, header);

            Assert.False(vm.LoadStateFromFile(path));
            Assert.Equal("Zx_ErrorTimexSnapshot:timex.z80", vm.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
