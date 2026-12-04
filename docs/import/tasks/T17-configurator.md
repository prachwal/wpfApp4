# T17 · Projektant konfiguracji maszyn

- Poziom: najtrudniejsze
- Zależy od: T12
- Blokada: brak

Źródło: `Features/WpfApp.Module.Emulator/ConfigurationDesigner` i `Families/Pc/Configurations`.
Ma sens dopiero po PC.

## Rozpoznanie

- [x] **T17.01** Przeczytany kod i testy źródłowe; spisane, co wpfApp4 już ma i czego nie przenosimy. — _dowód: docs/import/T17-configurator.md: opisane co robi projektant, co wpfApp4 już ma (kontrakty, walidator, plik z limitami, katalogi 9 płyt/kart, 18 presetów w tym 5 PS/2) a czego brak (PcHardwareMapper, BoardSwitches, sklep profili, kontroler, machine_configure, okno projektanta); błąd ścieżki ConfigurationsDirectory wskazującej na katalog wpf-app odnotowany._
- [x] **T17.02** `import_drift` przejrzany dla współdzielonych projektów; różniących się plików nie nadpisujemy. — _dowód: import_drift: Emu.Abstractions 37 identycznych, 6 różnych, 9 tylko w wpfApp4; cztery różne to pliki konfiguracji (MachineConfigurationContracts, ConfigurationValidator, ConfigurationFile, PlacedSettings) - nie nadpisujemy; EmulationContracts.cs i MediaContracts.cs też różne._
- [x] **T17.03** Zakres pierwszej wersji spisany w tym pliku i zaakceptowany przez właściciela. — _dowód: Zakres i plan etapowy A-E w docs/import/T17-configurator.md, zaakceptowany przez właściciela w panelu pytań 2026-12-04 (MCP przed oknem, id od nowa, hdd-folder od razu z zabezpieczeniami, katalog+settings); zapis w sekcji Decyzje właściciela, commit w repo._

## Implementacja

- [ ] **T17.04** Model konfiguracji (płyty, gniazda, karty): biblioteka bez WPF w osobnym projekcie, z przeniesionymi testami.
- [ ] **T17.05** (bramka) `import_verify` zielone po przeniesieniu biblioteki.
- [ ] **T17.06** Moduł UI (MVVM, `DynamicResource`, napisy en-US i pl-PL), zarejestrowany w `App:Modules`.
- [ ] **T17.07** Funkcje widoczne i sterowalne przez MCP aplikacji; kontrakt w `WpfApp4.Abstractions`.

## Zamknięcie

- [ ] **T17.08** W działającej aplikacji przez MCP sprawdzona funkcja i regresja pozostałych modułów.
- [ ] **T17.09** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T17.10** Dokumentacja zaktualizowana; osobny commit tylko z tym zadaniem.

## Specyficzne

- [ ] **T17.11** Walidacja plików konfiguracji jako danych niezaufanych (ścieżki, rozmiary).
- [ ] **T17.12** Zapis, usuwanie i otwieranie konfiguracji przez UI i MCP.
