# WpfApp4 — środowisko emulacji retro (.NET 10, WPF)

WpfApp4 to aplikacja desktopowa do emulacji komputerów retro, procesorów i urządzeń. Udostępnia modułowe widoki maszyn, narzędzia diagnostyczne oraz obsługę nośników i muzyki.

Obsługiwane maszyny i ograniczenia opisuje [indeks emulacji](docs/emulation/README.md). Kod projektu jest dostępny na [licencji MIT](LICENSE). Składniki zewnętrzne zachowują własne licencje.

ROM-y i obrazy dysków nie są dołączone. Część maszyn wymaga lokalnych plików firmware. Serwer MCP jest domyślnie wyłączony. Do lokalnej diagnostyki można ustawić `App:McpServer:Enabled` w `appsettings.json` na `true`.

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

## Subagenci i dobór modeli (optymalizacja kosztów)

Zadania asystenta są delegowane do dedykowanych subagentów zdefiniowanych w `.vibe/agents/` (jeden plik TOML na agenta; `*.bak` to kopie zapasowe, nie agenci). Każdy agent ma przypisany najtańszy model, który daje radę z jego typem zadania — wszystkie modele są hostowane przez Mistral i rozliczane na jednej fakturze.

| Agent | Model | Cena /1M (in–out) | Zadania i powód wyboru |
|---|---|---|---|
| `mechanic` | Devstral Small 1.1 | $0.07 / $0.28 | Edycje mechaniczne (renames, tłumaczenia `.resx`, boilerplate). Najtańszy model w katalogu wystarcza, bo każda zmiana jest już zdecydowana w promptcie. |
| `coder` | GLM 5.3 Flash | $0.15 / $0.50 | Standardowe feature'y, ViewModel/XAML, testy xUnit. Najlepszy stosunek wyniku do ceny na typowym zadaniu (~€0.03 vs ~€0.06 DeepSeeka za to samo zadanie, pomiar z A/B). |
| `debugger` | DeepSeek V4.1 Flash | $0.30 / $1.20 | DeepSeek tylko tam, gdzie ma przewagę: niejednoznaczne debugowanie wielomodułowe, głęboka weryfikacja (jednorazowe harnessy behawioralne, live sprawdzenie semantyki rdzenia), bugi które przeżyły pierwszą poprawkę. |
| `explorer` | GLM 5.3 Flash | $0.15 / $0.50 | Read-only eksploracja i inwentaryzacja repo. Kontekst 1M wystarcza do czytania wielu plików bez kompaktowania; Terminal-Bench 2.1: 84.3 — blisko czołówki, więc precyzja `file:line` nie cierpi. |
| `verifier` | GLM 5.3 Flash | $0.15 / $0.50 | Weryfikacja w działającej aplikacji przez `wpfapp4-runtime` MCP. Multimodalny — musi czytać screenshoty okien, czego Devstral (tekstowy) nie potrafi. |
| `analyst` | GLM 5.3 | $1.40 / $4.40 | Eskalacja: review wysokiego ryzyka (architektura, wielomodułowe bug hunty) i analiza hot-pathów emulacji (skill `emulation-performance`). Najmocniejszy reasoning we flocie; koszt kontrolowany rzadkością użycia i jednym strzałem na destylacie faktów. |

Zasady ogólne:

- Nigdy nie delegować do **Mistral Medium 3.5** — najdroższy model w katalogu, zdominowany przez tańsze i mocniejsze opcje.
- Wolumen pracy (czytanie repo, edycje, testy, weryfikacja) zawsze na tanim flash-tierze; drogi model (`analyst` — GLM 5.3) dostaje wyłącznie destylat faktów i odpowiada jednym strzałem, więc koszt absolutny pozostaje niski (~$0.10 na wywołanie) mimo wyższej stawki.
- Nowe pliki agentów podchwycane są przez świeże sesje Vibe (rejestr subagentów jest wczytywany na starcie sesji).

Cennik: [oficjalna strona Mistral — API pricing](https://docs.mistral.ai/inference/pricing) · [cennik ułatwiający porównanie modeli](https://pricepertoken.com/pricing-page/provider/mistral-ai). Ceny z grudnia 2026; przed kolejną optymalizacją zweryfikować u źródła.
