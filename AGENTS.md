# WpfApp4 — Project Guidelines

## Tech Stack & Architecture
- **Platform**: WPF on `.NET 10` (`net10.0-windows`), C# 14 (`Nullable=enable`, `ImplicitUsings=enable`, `AnalysisLevel=latest-recommended`).
- **UI Theme**: Native WPF Fluent theme (`ThemeMode="System"` in `App.xaml`) with runtime switching via `IThemeService` (`AppTheme`: `System`, `Light`, `Dark`).
- **Hosting & DI**: `Microsoft.Extensions.Hosting` (`Host.CreateApplicationBuilder()`) configured in `src/WpfApp4/App.xaml.cs`, with strongly-typed options bound from `appsettings.json` (`AppOptions`).
- **MVVM**: `CommunityToolkit.Mvvm` with ViewModel-first navigation (`INavigationService` + `DataTemplate` mappings in `src/WpfApp4/Views/ViewTemplates.xaml`).
- **Tests**: `xUnit` project in `tests/WpfApp4.Tests/` targeting `net10.0-windows`.

## Engineering Rules
- **Central Package Management**: Always declare NuGet package versions in `Directory.Packages.props`; never put `Version="..."` attributes in `.csproj` files.
- **Zero Code-Behind Business Logic**: Keep `.xaml.cs` files limited to `InitializeComponent()` and `DataContext` assignment (for `MainWindow`). Put all state, validation, and commands in ViewModels.
- **Modern MVVM Toolkit Syntax**: Use C# `partial` properties with `[ObservableProperty]` (e.g., `public partial string Name { get; set; }`) and `[RelayCommand]` to avoid `MVVMTK0045` warnings.
- **High-Performance Logging**: Use `[LoggerMessage]` source-generated partial methods instead of `ILogger.Log*` extension calls (`CA1848`).
- **Fluent Theme Safety**: Reference Fluent theme resources with `{DynamicResource ...}` (never `{StaticResource ...}`) so runtime Light/Dark/System theme switching works cleanly.
- **Testability**: Keep services behind interfaces (`INavigationService`, `IThemeService`) and avoid direct `Application.Current` dependencies in ViewModels. Add unit tests in `tests/WpfApp4.Tests/` for every new ViewModel or service.
- **Zero-Warning Build**: Every change must build with `0` warnings and `0` errors.

## Verification Commands
```powershell
dotnet build WpfApp4.slnx
dotnet test WpfApp4.slnx
dotnet run --project src/WpfApp4/WpfApp4.csproj
```
