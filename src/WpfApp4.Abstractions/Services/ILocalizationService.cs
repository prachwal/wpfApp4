using System.ComponentModel;
using System.Globalization;

namespace WpfApp4.Services;

public interface ILocalizationService : INotifyPropertyChanged
{
    CultureInfo CurrentCulture { get; }

    string this[string key] { get; }

    event EventHandler<CultureInfo>? LanguageChanged;

    string GetString(string key);

    string Format(string key, params object[] args);

    string GetThemeDisplayName(AppTheme theme);

    void SetLanguage(string cultureName);
}
