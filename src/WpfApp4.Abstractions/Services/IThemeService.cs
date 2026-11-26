namespace WpfApp4.Services;

public interface IThemeService
{
    AppTheme CurrentTheme { get; }

    event EventHandler<AppTheme>? ThemeChanged;

    void ApplyTheme(AppTheme theme);
}
