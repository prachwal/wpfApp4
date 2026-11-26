# WpfApp4 — Project Guidelines

## Stack & Architecture
- **WPF `.NET 10`** (`net10.0-windows`), C# 14 (`Nullable`, `ImplicitUsings`, `AnalysisLevel=latest-recommended`).
- **Fluent Theme**: `ThemeMode="System"` in `App.xaml`, runtime switching via `IThemeService` (`System`, `Light`, `Dark`).
- **Hosting & DI**: `Microsoft.Extensions.Hosting` in `src/WpfApp4/App.xaml.cs`, options in `AppOptions` (`appsettings.json`), persisted settings via `IUserSettingsService`.
- **MVVM & Localization**: `CommunityToolkit.Mvvm`, ViewModel-first navigation (`INavigationService` + per-module `*Templates.xaml`), runtime i18n via `ILocalizationService` (`pl-PL` default, `en-US`) backed by `Resources/Strings*.resx`.
- **Modular Architecture**: Shared contracts in `WpfApp4.Abstractions`; per-page modules in `src/Modules/WpfApp4.Modules.*` dynamically loaded via `App:Modules` in `appsettings.json`.
- **Versioning & Tests**: Global MSBuild version overrides (`-p:AppVersion=X.Y.Z`) in `Directory.Build.props` (`IAppVersionProvider`); `xUnit` test assemblies aligned 1:1 in `tests/` (`WpfApp4.Tests`, `WpfApp4.Abstractions.Tests`) and `tests/Modules/` (`WpfApp4.Modules.*.Tests`).

## Engineering Rules
- **Central Package Management**: Versions only in `Directory.Packages.props`; never in `.csproj`.
- **Zero Code-Behind Logic**: Keep `.xaml.cs` to `InitializeComponent()` (and `DataContext` in `MainWindow`).
- **Modern MVVM**: Use C# `partial` properties with `[ObservableProperty]` and `[RelayCommand]` (no `MVVMTK0045`).
- **Logging**: Use `[LoggerMessage]` source-generated partial methods (no `CA1848`).
- **Fluent Theme**: Always use `{DynamicResource ...}` for theme brushes/styles.
- **Localization**: Put all user-facing UI strings in `Resources/Strings.resx` (`en-US`) and `Resources/Strings.pl.resx` (`pl-PL`); never hardcode UI text in XAML/ViewModels.
- **Testability & Build**: Keep services behind interfaces, add xUnit tests for new ViewModels/services, require `0` warnings and `0` errors.

## Token & Model Optimization
- **Always pick the cheapest sensible model tier** when invoking subagents (`invoke_subagent`):
  - `flash_lite`: mechanical edits, renames, `.resx` translations, formatting, boilerplate, simple lookups.
  - `flash`: standard features, ViewModels/XAML, unit tests, well-scoped bug fixes, implementing an approved plan.
  - `pro` / `inherit`: only for complex architecture, ambiguous multi-module debugging, or high-risk reviews.
- **Plan → Delegate**: On a stronger main model, write a concise file-level plan and delegate implementation/test loops to `coder` on `flash` (or `flash_lite`) so edit iterations run in a clean, cheaper context.
- **Minimize token waste**:
  - Batch independent reads, searches, and edits in parallel; never re-read unchanged files.
  - Read only needed line ranges on large files; keep rules/skills concise (progressive disclosure).
  - Run one chained verification command after all edits using terse output (`--nologo -v minimal`).
  - Suggest `/compact` when main conversation history grows long.

## Verification
```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test WpfApp4.slnx --no-build --nologo -v minimal
```
