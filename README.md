# WpfApp4 — Placeholder aplikacji WPF (.NET 10)

Nowoczesny szkielet (placeholder) aplikacji desktopowej **WPF na .NET 10** skonfigurowany zgodnie z aktualnymi praktykami.

Dokumentacja projektu: [indeks dokumentacji](docs/README.md).

## Kluczowe elementy konfiguracji

- **.NET 10 (`net10.0-windows`)** oraz **C# 14** (`Nullable`, `ImplicitUsings`, `AnalysisLevel=latest-recommended`).
- **Natywny motyw Fluent** (`ThemeMode="System"` w `App.xaml` + przełączanie `System / Light / Dark` w czasie rzeczywistym).
- **Generic Host + Dependency Injection** (`Microsoft.Extensions.Hosting`) z obsługą konfiguracji (`appsettings.json` -> `AppOptions`) i logowania (`[LoggerMessage]`).
- **MVVM** w oparciu o **CommunityToolkit.Mvvm** (`partial` `[ObservableProperty]`, `[RelayCommand]`, zero logiki biznesowej w code-behind).
- **Nawigacja ViewModel-first** (`INavigationService` + mapowanie `DataTemplate` w `Views/ViewTemplates.xaml`).
- **Globalne wersjonowanie przez parametry budowania** (`Directory.Build.props`, `IAppVersionProvider`) z automatycznym podbijaniem wersji o `+0.0.1` (`scripts/version.ps1`).
- **CI/CD i automatyczne release'y** dla **GitHub Actions** (`.github/workflows/ci-release.yml`) oraz **GitLab CI** (`.gitlab-ci.yml`) przy Pull/Merge Request do `main` oraz commitach do `main`.
- **Central Package Management** (`Directory.Packages.props`), nowoczesny format solucji **`.slnx`**, zadania VS Code (`.vscode/`), konfiguracja Antigravity (`AGENTS.md`, `.agents/`).
- **Projekt testów jednostkowych** (`xUnit`) w `tests/WpfApp4.Tests`.

## Globalne wersjonowanie (nadpisywanie parametrami budowania)

Domyślna wersja zdefiniowana w `Directory.Build.props` to **`0.0.1`**. Wszystkie metadane (`Version`, `AssemblyVersion`, `FileVersion`, `InformationalVersion`) oraz wersja wyświetlana w aplikacji (`IAppVersionProvider`) można nadpisać parametrami MSBuild:

```powershell
# Nadpisanie parametrem AppVersion lub Version (automatycznie ustawia AssemblyVersion, FileVersion i InformationalVersion)
dotnet build WpfApp4.slnx -p:AppVersion=0.0.2
dotnet build WpfApp4.slnx -p:Version=0.0.2
dotnet publish src/WpfApp4/WpfApp4.csproj -c Release -p:AppVersion=0.0.2

# Nadpisanie osobno prefiksem i sufiksem (np. prerelease)
dotnet build WpfApp4.slnx -p:VersionPrefix=0.0.2 -p:VersionSuffix=rc.1

# Wyliczenie kolejnej wersji (+0.0.1 na podstawie tagów git vX.Y.Z)
pwsh -File scripts/version.ps1
```

## CI/CD i automatyczne release'y (+0.0.1)

- **GitHub Actions** (`.github/workflows/ci-release.yml`):
  - Uruchamiany dla `pull_request` do `main`, `push` do `main`, tagów `v*.*.*` oraz ręcznie (`workflow_dispatch`).
  - Wylicza kolejną wersję (`+0.0.1` względem ostatniego stabilnego tagu `vX.Y.Z`, start od `0.0.1`), buduje z `-p:AppVersion=...`, uruchamia testy, pakuje `WpfApp4-<wersja>-win-x64.zip` + `.sha256` i tworzy GitHub Release (dla PR jako prerelease `vX.Y.Z-pr.<nr>`).
- **GitLab CI** (`.gitlab-ci.yml`):
  - Uruchamiany dla Merge Request (PR) do `main`, commitów na `main` oraz tagów `v*.*.*`.
  - Wylicza kolejną wersję (`+0.0.1`, dla MR z sufiksem `-mr.<IID>`), buduje i testuje na Windows runnerze z `-p:AppVersion=...`, publikuje paczkę do GitLab Generic Package Registry i tworzy GitLab Release za pomocą `release-cli`.

## Uruchamianie i testy

```powershell
# Zbudowanie solucji
dotnet build WpfApp4.slnx

# Uruchomienie testów jednostkowych
dotnet test WpfApp4.slnx

# Uruchomienie aplikacji WPF
dotnet run --project src/WpfApp4/WpfApp4.csproj
```
