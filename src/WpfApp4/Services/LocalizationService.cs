using System.Globalization;
using System.Resources;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.Services;

public sealed partial class LocalizationService : ObservableObject, ILocalizationService
{
    private static readonly CultureInfo DefaultCulture = CultureInfo.GetCultureInfo("pl-PL");
    private readonly ResourceManager _resourceManager = new("WpfApp4.Resources.Strings", typeof(LocalizationService).Assembly);

    public CultureInfo CurrentCulture { get; private set; } = DefaultCulture;

    public string this[string key] => GetString(key);

    public event EventHandler<CultureInfo>? LanguageChanged;

    public string GetString(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _resourceManager.GetString(key, CurrentCulture) ?? key;
    }

    public string Format(string key, params object[] args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(args);
        return string.Format(CurrentCulture, GetString(key), args);
    }

    public string GetThemeDisplayName(AppTheme theme)
    {
        string key = theme switch
        {
            AppTheme.System => "Theme_System",
            AppTheme.Light => "Theme_Light",
            AppTheme.Dark => "Theme_Dark",
            _ => "Theme_System"
        };

        return GetString(key);
    }

    public void SetLanguage(string cultureName)
    {
        CultureInfo resolved = ResolveCulture(cultureName);
        CurrentCulture = resolved;

        CultureInfo.DefaultThreadCurrentUICulture = resolved;
        CultureInfo.DefaultThreadCurrentCulture = resolved;

        OnPropertyChanged(nameof(CurrentCulture));
        OnPropertyChanged("Item[]");
        LanguageChanged?.Invoke(this, resolved);
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return DefaultCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(cultureName.Trim(), predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return DefaultCulture;
        }
    }
}
