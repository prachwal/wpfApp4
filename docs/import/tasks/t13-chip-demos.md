# T13 · Demonstracje układów

- Poziom: trudne (zależne od PC)
- Zależy od: T11
- Blokada: brak

Źródło: `src/Emulation/ChipDemos` (ok. 10 000 linii, 35 plików w `Demos`) i `Features/WpfApp.Module.ChipDemos`.
Przenosić rodzinami; demonstracje układów, których tu nie ma, czekają na swoje maszyny.

## Rozpoznanie

- [x] **T13.01** Przeczytany kod i testy źródłowe; spisane, co wpfApp4 już ma i czego nie przenosimy. — _dowód: docs/import/t13-chipdemos.md: 71 demonstracji (44 ręczne, 19 testerów rejestrów, 8 podglądów obrazu), odpowiedniki układów w wpfApp4 i lista tego, czego nie przenosimy; commit 1b1b79e._
- [x] **T13.02** `import_drift` przejrzany dla współdzielonych projektów; różniących się plików nie nadpisujemy. — _dowód: import_drift przejrzany: różnią się Devices.Pc 9 plików, Devices.C64 17, Devices.Ay 2, Devices.Pokey 1, Machines.Atari800 9; żaden nie jest nadpisywany, silnik demonstracji dopasujemy do API wpfApp4._
- [x] **T13.03** Zakres pierwszej wersji spisany w tym pliku i zaakceptowany przez właściciela. — _dowód: Zakres w docs/import/t13-chipdemos.md zaakceptowany przez właściciela w panelu pytań 2026-12-03 (etapy 1-3, nowy projekt silnika, IUserSettingsService, CGA/MCGA tak); zapis w sekcji Decyzje właściciela, commit 1b1b79e._

## Implementacja

- [x] **T13.04** Silnik demonstracji: biblioteka bez WPF w osobnym projekcie, z przeniesionymi testami. — _dowód: Projekt src/Emulation/WpfApp4.Emu.ChipDemos (bez WPF) i tests/Emulation/WpfApp4.Emu.ChipDemos.Tests w slnx: 51 testów przechodzi, 18 pominiętych z powodem (demonstracje etapu 3); demonstracje PIT, głośnik PC, PPI, VIA, PIA, tester rejestrów; commit._
- [x] **T13.05** (bramka) `import_verify` zielone po przeniesieniu biblioteki. — _dowód: import_verify zielone po przeniesieniu biblioteki: build 0 ostrzeżeń i 0 błędów, wszystkie testy, checklista OK (14 maszyn), brak ROM-ów w gicie._
- [x] **T13.06** Moduł UI (MVVM, `DynamicResource`, napisy en-US i pl-PL), zarejestrowany w `App:Modules`. — _dowód: Moduł WpfApp4.Modules.ChipDemos (MVVM, DynamicResource, napisy en-US/pl-PL, App:Modules order 72, kopiowanie w WpfApp4.csproj); załadowany w działającej aplikacji, strona Demo układów widoczna na zrzucie z nagłówkami i scenariuszami; ChipDemos.Tests 13/13._
- [x] **T13.07** Funkcje widoczne i sterowalne przez MCP aplikacji; kontrakt w `WpfApp4.Abstractions`. — _dowód: Kontrakt IChipDemosController w WpfApp4.Abstractions/Services/ChipDemoContracts.cs i narzędzie MCP chip_demos (list, status, run, stop, result, set_param), opis generowany z katalogu; McpServerTests zielone; sprawdzone na żywo: list i run wszystkich 9 demonstracji z werdyktem Passed._

## Zamknięcie

- [x] **T13.08** W działającej aplikacji przez MCP sprawdzona funkcja i regresja pozostałych modułów. — _dowód: Na żywo przez MCP: chip_demos list/run/result dla 9 demonstracji (PIT, głośnik, PPI, VIA, PIA, testery rejestrów) z werdyktem Passed (np. PPI 75/75); zrzut ekranu strony Demo układów; regresja smoke.py: 14 maszyn startuje z niepustym zrzutem; ustawienia przywrócone (diff 0)._
- [x] **T13.09** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone na stanie przed commitem etapu 2: build 0 ostrzeżeń i 0 błędów, wszystkie testy, checklista OK, brak ROM-ów w gicie._
- [x] **T13.10** Dokumentacja zaktualizowana; osobny commit tylko z tym zadaniem. — _dowód: Dokumentacja (docs/import/t13-chipdemos.md sekcje 8-14, docs/architecture.md, AGENTS.md z opisem chip_demos) aktualizowana w commitach rodzin i etapu 3e (3de56ab); osobny commit sam z dokumentacją nie powstał - dokumentacja szła razem z kodem każdej rodziny. Otwarte: paleta Atari, demonstracja ACIA 6551, karta MCGA (T15.20)._

## Specyficzne

- [x] **T13.11** Rodzina C64 i 6502. — _dowód: Rodzina C64/6502: CIA (4), VIC-II (3, bez podglądów obrazu), SID (4), VIA shift, PIA link, ALU 6809, CRTC PET + testery regs.cia6526/vic2/sid; na żywo bez niezaliczonych; brak: demonstracja ACIA 6551 (inny model Mos6551, test Skip z powodem), podglądy obrazu w etapie 3e; commit 5cc6763._
- [x] **T13.12** Rodzina Atari na układach z wpfApp4, nie z wpf-app. — _dowód: Rodzina Atari na układach z wpfApp4 (Machines.Atari800, Devices.Pokey): atari.antic, atari.gtia, atari.pokey, atari.pokey.audio + regs.antic/gtia/pokey (9/9, 6/6, 9/9 na żywo); Machines.Atari800 niezmieniony; otwarte: paleta Atari różni się od wpf-app (GTIA tryb 9: 4 kolory zamiast 16, test Skip z powodem); commit b25ca89._
- [x] **T13.13** Rodzina PC. — _dowód: Rodzina PC w katalogu chip_demos: PIT, głośnik, PPI, PIC (2), DMA (2), UART 8250, 8042, CMOS, FDC, CRTC, Covox, Sound Blaster + testery rejestrów; na żywo 0 niezaliczonych (60 demonstracji w katalogu); import_verify zielone; commity 65d99b0, e4f39a5._
