# WpfApp4 — Placeholder aplikacji WPF (.NET 10)

Nowoczesny szkielet (placeholder) aplikacji desktopowej **WPF na .NET 10** skonfigurowany zgodnie z aktualnymi praktykami.

## Kluczowe elementy konfiguracji

- **.NET 10 (`net10.0-windows`)** oraz **C# 14** (`Nullable`, `ImplicitUsings`, `AnalysisLevel=latest-recommended`).
- **Natywny motyw Fluent** (`ThemeMode="System"` w `App.xaml` + przełączanie `System / Light / Dark` w czasie rzeczywistym).
- **Generic Host + Dependency Injection** (`Microsoft.Extensions.Hosting`) z obsługą konfiguracji (`appsettings.json` -> `AppOptions`) i logowania (`ILogger`).
- **MVVM** w oparciu o **CommunityToolkit.Mvvm** (`partial` `[ObservableProperty]`, `[RelayCommand]`, zero logiki biznesowej w code-behind).
- **Nawigacja ViewModel-first** (`INavigationService` + mapowanie `DataTemplate` w `Views/ViewTemplates.xaml`).
- **Globalna obsługa nieprzechwyconych wyjątków** (`DispatcherUnhandledException`, `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`).
- **Central Package Management** (`Directory.Packages.props`), współdzielony `Directory.Build.props`, nowoczesny format solucji **`.slnx`** oraz `.editorconfig`.
- **Projekt testów jednostkowych** (`xUnit`) w `tests/WpfApp4.Tests`.

## Struktura projektu

```text
WpfApp4.slnx
Directory.Build.props
Directory.Packages.props
src/
  WpfApp4/
    Configuration/       # Silnie typowane opcje z appsettings.json
    Services/            # INavigationService, IThemeService
    ViewModels/          # MainWindowViewModel, HomeViewModel, WorkspaceViewModel, SettingsViewModel
    Views/               # MainWindow, widoki UserControl oraz ViewTemplates.xaml
    App.xaml(.cs)        # Konfiguracja Host/DI, Fluent Theme, obsługa wyjątków
    appsettings.json     # Konfiguracja aplikacji i logowania
tests/
  WpfApp4.Tests/         # Testy jednostkowe serwisów i ViewModeli
```

## Uruchamianie i testy

```powershell
# Zbudowanie solucji
dotnet build

# Uruchomienie testów jednostkowych
dotnet test

# Uruchomienie aplikacji WPF
dotnet run --project src/WpfApp4/WpfApp4.csproj
```

## Jak dodać nowy widok

1. Utwórz klasę ViewModelu dziedziczącą po `ViewModelBase` w `src/WpfApp4/ViewModels/`.
2. Utwórz odpowiadający `UserControl` w `src/WpfApp4/Views/`.
3. Dodaj mapowanie `DataTemplate` w `src/WpfApp4/Views/ViewTemplates.xaml`.
4. Zarejestruj ViewModel w `App.ConfigureServices` oraz dodaj wpis w `MainWindowViewModel.NavigationItems`.
