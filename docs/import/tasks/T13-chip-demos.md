# T13 · Demonstracje układów

- Poziom: trudne (zależne od PC)
- Zależy od: T11
- Blokada: brak

Źródło: `src/Emulation/ChipDemos` (ok. 10 000 linii, 35 plików w `Demos`) i `Features/WpfApp.Module.ChipDemos`.
Przenosić rodzinami; demonstracje układów, których tu nie ma, czekają na swoje maszyny.

## Rozpoznanie

- [ ] **T13.01** Przeczytany kod i testy źródłowe; spisane, co wpfApp4 już ma i czego nie przenosimy.
- [ ] **T13.02** `import_drift` przejrzany dla współdzielonych projektów; różniących się plików nie nadpisujemy.
- [ ] **T13.03** Zakres pierwszej wersji spisany w tym pliku i zaakceptowany przez właściciela.

## Implementacja

- [ ] **T13.04** Silnik demonstracji: biblioteka bez WPF w osobnym projekcie, z przeniesionymi testami.
- [ ] **T13.05** (bramka) `import_verify` zielone po przeniesieniu biblioteki.
- [ ] **T13.06** Moduł UI (MVVM, `DynamicResource`, napisy en-US i pl-PL), zarejestrowany w `App:Modules`.
- [ ] **T13.07** Funkcje widoczne i sterowalne przez MCP aplikacji; kontrakt w `WpfApp4.Abstractions`.

## Zamknięcie

- [ ] **T13.08** W działającej aplikacji przez MCP sprawdzona funkcja i regresja pozostałych modułów.
- [ ] **T13.09** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T13.10** Dokumentacja zaktualizowana; osobny commit tylko z tym zadaniem.

## Specyficzne

- [ ] **T13.11** Rodzina C64 i 6502.
- [ ] **T13.12** Rodzina Atari na układach z wpfApp4, nie z wpf-app.
- [ ] **T13.13** Rodzina PC.
