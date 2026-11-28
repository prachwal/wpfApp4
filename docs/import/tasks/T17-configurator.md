# T17 · Projektant konfiguracji maszyn

- Poziom: najtrudniejsze
- Zależy od: T12
- Blokada: brak

Źródło: `Features/WpfApp.Module.Emulator/ConfigurationDesigner` i `Families/Pc/Configurations`.
Ma sens dopiero po PC.

## Rozpoznanie

- [ ] **T17.01** Przeczytany kod i testy źródłowe; spisane, co wpfApp4 już ma i czego nie przenosimy.
- [ ] **T17.02** `import_drift` przejrzany dla współdzielonych projektów; różniących się plików nie nadpisujemy.
- [ ] **T17.03** Zakres pierwszej wersji spisany w tym pliku i zaakceptowany przez właściciela.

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
