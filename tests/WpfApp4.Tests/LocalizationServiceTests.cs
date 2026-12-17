using System.Collections;
using System.Globalization;
using System.Resources;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class LocalizationServiceTests
{
    [Fact]
    public void Sg1000Resources_ExistInBothLanguages()
    {
        ResourceManager manager = new("WpfApp4.Resources.Strings", typeof(LocalizationService).Assembly);
        ResourceSet? neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false);
        ResourceSet? polish = manager.GetResourceSet(CultureInfo.GetCultureInfo("pl"), true, false);
        Assert.NotNull(neutral);
        Assert.NotNull(polish);

        string[] keys =
        [
            "Sg1000_ProfileSg1000", "Sg1000_ProfileSc3000", "Sg1000_InputLabel",
            "Sg1000_CartridgeHeader", "Sg1000_NoCartridge", "Sg1000_InsertCartridge",
            "Sg1000_EjectCartridge", "Sg1000_CartridgeBrowseTitle", "Sg1000_CartridgeFilter"
        ];
        foreach (string key in keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(neutral.GetString(key)), key);
            Assert.False(string.IsNullOrWhiteSpace(polish.GetString(key)), key);
        }
    }

    [Fact]
    public void DefaultCulture_IsPolish_AndReturnsPolishStringsAndThemeNames()
    {
        LocalizationService service = new();

        Assert.Equal("pl-PL", service.CurrentCulture.Name);
        Assert.Equal("Start", service["Nav_Home"]);
        Assert.Equal("Obszar roboczy", service.GetString("Nav_Workspace"));
        Assert.Equal("Ustawienia", service.GetString("Nav_Settings"));
        Assert.Equal("Systemowy", service.GetThemeDisplayName(AppTheme.System));
        Assert.Equal("Jasny", service.GetThemeDisplayName(AppTheme.Light));
        Assert.Equal("Ciemny", service.GetThemeDisplayName(AppTheme.Dark));
    }

    [Fact]
    public void SetLanguage_ToEnglish_UpdatesStringsAndRaisesNotifications()
    {
        LocalizationService service = new();
        List<string?> changedProperties = [];
        CultureInfo? eventCulture = null;

        service.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);
        service.LanguageChanged += (_, culture) => eventCulture = culture;

        service.SetLanguage("en-US");

        Assert.Equal("en-US", service.CurrentCulture.Name);
        Assert.Equal("en-US", eventCulture?.Name);
        Assert.Contains(nameof(ILocalizationService.CurrentCulture), changedProperties);
        Assert.Contains("Item[]", changedProperties);

        Assert.Equal("Home", service["Nav_Home"]);
        Assert.Equal("Workspace", service.GetString("Nav_Workspace"));
        Assert.Equal("Settings", service.GetString("Nav_Settings"));
        Assert.Equal("System", service.GetThemeDisplayName(AppTheme.System));
        Assert.Equal("Light", service.GetThemeDisplayName(AppTheme.Light));
        Assert.Equal("Dark", service.GetThemeDisplayName(AppTheme.Dark));
    }

    [Fact]
    public void SetLanguage_WithNullWhitespaceOrInvalidCulture_FallsBackToPolish()
    {
        LocalizationService service = new();

        service.SetLanguage("en-US");
        Assert.Equal("en-US", service.CurrentCulture.Name);

        service.SetLanguage("   ");
        Assert.Equal("pl-PL", service.CurrentCulture.Name);

        service.SetLanguage("en-US");
        service.SetLanguage("xx-INVALID-CULTURE");
        Assert.Equal("pl-PL", service.CurrentCulture.Name);
    }

    [Fact]
    public void ResourceFiles_NeutralAndPolishHaveFullKeyParity()
    {
        ResourceManager manager = new("WpfApp4.Resources.Strings", typeof(LocalizationService).Assembly);

        ResourceSet? neutralSet = manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false);
        ResourceSet? polishSet = manager.GetResourceSet(CultureInfo.GetCultureInfo("pl"), createIfNotExists: true, tryParents: false);

        Assert.NotNull(neutralSet);
        Assert.NotNull(polishSet);

        Dictionary<string, string?> neutralEntries = neutralSet
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => entry.Value as string, StringComparer.Ordinal);

        Dictionary<string, string?> polishEntries = polishSet
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => entry.Value as string, StringComparer.Ordinal);

        Assert.NotEmpty(neutralEntries);

        foreach ((string key, string? neutralValue) in neutralEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(neutralValue), $"Neutral resource key '{key}' is empty.");
            Assert.True(polishEntries.TryGetValue(key, out string? polishValue), $"Missing Polish translation for key '{key}'.");
            Assert.False(string.IsNullOrWhiteSpace(polishValue), $"Polish resource key '{key}' is empty.");
        }

        foreach (string key in polishEntries.Keys)
        {
            Assert.True(neutralEntries.ContainsKey(key), $"Polish resource key '{key}' does not exist in neutral Strings.resx.");
        }
    }
}
