# Import funkcji z `wpf-app` do `wpfApp4`

Źródło: `..\wpf-app` (tylko do odczytu). Cel: ta solucja. Zadania idą od najprostszych do najtrudniejszych.
Stan procesu to wyłącznie checklisty w [tasks/](tasks/). Zmieniaj je przez MCP `wpfapp4-import`.

## Zadania

| Zadanie | Zakres | Poziom | Zależy od |
| :--- | :--- | :--- | :--- |
| [T00](tasks/t00-baseline.md) | Zabezpieczenie i audyt różnic | przygotowanie | – |
| [T01](tasks/t01-console6502.md) | Konsola 6502 (wzorzec modułu) | bardzo łatwe | T00 |
| [T02](tasks/t02-apple1.md) | Apple I | łatwe | T01 |
| [T03](tasks/t03-cpm.md) | CP/M 8080 i Z80 | łatwe | T01 |
| [T04](tasks/t04-trs80.md) | TRS-80 Model I | łatwe | T01 |
| [T05](tasks/t05-vic20.md) | VIC-20 | średnie | T01 |
| [T06](tasks/t06-plus4.md) | Plus/4, C16, C116 | średnie | T05 |
| [T07](tasks/t07-pet.md) | PET | trudne | T05 |
| [T08](tasks/t08-superpet.md) | SuperPET (opcjonalne, zablokowane: prawa do ROM) | trudne | T07 |
| [T09](tasks/t09-vt100.md) | Terminal VT100 | trudne | T00 |
| [T10](tasks/t10-cpu-8086.md) | Procesor 8086/8088 i 8087 | trudne | T00 |
| [T11](tasks/t11-pc-xt-core.md) | PC 5150/XT: rdzeń | bardzo trudne | T10 |
| [T12](tasks/t12-pc-xt-peripherals.md) | PC XT: karty i porty | bardzo trudne | T11 |
| [T13](tasks/t13-chip-demos.md) | Demonstracje układów | trudne | T11 |
| [T14](tasks/t14-pc-at.md) | PC/AT 286 i VGA | bardzo trudne | T12 |
| [T15](tasks/t15-ps2.md) | PS/2 | bardzo trudne | T14 |
| [T16](tasks/t16-pc-386.md) | PC 386, sieć, CD-ROM | najtrudniejsze | T14 |
| [T17](tasks/t17-configurator.md) | Projektant konfiguracji | najtrudniejsze | T12 |

### Braki w funkcjach wspólnych (z audytu T00.06)

Zależą tylko od T00. Są w większości prostsze niż nowe maszyny, ale `import_next` wskazuje zadania po numerach,
więc te bierz świadomie (`import_task`), gdy mają mieć pierwszeństwo.

| Zadanie | Zakres | Poziom |
| :--- | :--- | :--- |
| [T18](tasks/t18-music-formats.md) | Muzyka: komunikaty, pętla, ZXAY, SAP | łatwe, SAP trudne |
| [T19](tasks/t19-adlib-tester.md) | Tester AdLib | łatwe |
| [T20](tasks/t20-media-explorer.md) | Przeglądarka nośników | średnie |
| [T21](tasks/t21-c64-peripherals.md) | Peryferia C64 z gotowym rdzeniem | średnie |
| [T22](tasks/t22-video-and-printer.md) | Wideo Atari, CRT, drukarka Kaypro | średnie |
| [T23](tasks/t23-framebuffer.md) | Shadery CRT i demonstracje | trudne |

Wzorzec dodawania maszyny: [new-machine-pattern.md](new-machine-pattern.md).

Kolejność to ocena na podstawie rozmiaru kodu i brakujących zależności; po T01 warto ją skorygować.
Nie planujemy: zdalnego sterowania HTTP (zastępuje je MCP aplikacji), osobnych hostów `Emulator`/`Tools`,
zakładki „Start” (szablon). Demonstracje framebuffera i odtwarzacz muzyki porównuje audyt w T00.

## Notatki z rozpoznania i wykonania

Pliki poniżej zapisują ustalenia i stan z określonego momentu. Checklisty w `tasks/` pozostają źródłem prawdy o postępie procesu; dokumenty funkcji w `emulation/` pozostają źródłem prawdy o bieżącym zachowaniu produktu.

| Etap | Notatka |
|---|---|
| T00 | [Punkt odniesienia i audyt różnic](audit-t00.md) |
| T11 | [Rdzeń PC XT](t11-core.md) |
| T12 | [Karty i porty PC XT](t12-cards.md) |
| T13 | [Rozpoznanie demonstracji układów](t13-chipdemos.md) |
| T14 | [Rdzeń PC/AT](t14-core.md) |
| T15 | [Rozpoznanie PS/2](t15-ps2.md) |
| T16 | [Rozpoznanie PC 386, sieci i CD-ROM](t16-pc386.md) |
| T17 | [Rozpoznanie Konfiguratora](t17-configurator.md) |
| T18 | [Odtwarzacz muzyki](t18-music.md) |
| T19 | [Tester AdLib](t19-adlib.md) |
| T20 | [Przeglądarka nośników](t20-media.md) |
| T21 | [Peryferia C64](t21-c64.md) |

## Zasady, żeby nie popsuć aplikacji

1. **Nie nadpisuj istniejącego kodu wersją z `wpf-app`.** wpfApp4 poszedł dalej (Z80, Atari, CPC, Kaypro, MSX).
   Przed zadaniem sprawdź `import_drift`. Poprawki przenoś pojedynczo, z testem.
2. **Nowa maszyna to nowe projekty i nowy moduł.** Zmiany we wspólnych projektach tylko dodające, w osobnym commicie.
3. **Jedno zadanie naraz, osobna gałąź i commit.** Wycofanie zadania to wycofanie jego commitów
   albo usunięcie modułu z `App:Modules`.
4. **Bramki.** Punkty `(bramka)` da się odhaczyć tylko po zielonym `import_verify`, wykonanym po ostatniej
   zmianie w `src/` i `tests/`.
5. **Każde odhaczenie ma dowód** (co sprawdzono i z jakim wynikiem).
6. **ROM-y i fonty nigdy w repo** (jedyny wyjątek: otwarty font
   [Spleen 8x16](../../src/WpfApp4.Abstractions/Assets/Fonts/Spleen/README.md), przypięty sumą w strażniku). Ani pliki, ani ich bajty w kodzie czy testach. Pliki leżą lokalnie w
   ignorowanym `roms/` (fonty ekranu rastrowego w `roms/fonts/`). W repo jest tylko inwentarz
   [roms/manifest.json](../../roms/manifest.json): nazwy, rozmiary, sumy i źródła; odświeża go
   `python scripts/rom-inventory.py`. Testy na prawdziwych plikach pomijają się, gdy ich brak.
   `import_verify` odrzuca ROM-y i fonty po rozszerzeniu i katalogu `roms/`; bajtów wklejonych
   do kodu nie wykryje.
7. Obowiązują [AGENTS.md](../../AGENTS.md) i synchronizacja dokumentacji emulacji.

## MCP `wpfapp4-import`

Serwer stdio z [tools/import-mcp/server.py](../../tools/import-mcp/server.py), wpisany w `.mcp.json`
(Python 3, tylko biblioteka standardowa). Działa bez uruchomionej aplikacji. Po zmianie `.mcp.json`
trzeba ponownie połączyć serwery MCP w kliencie.

| Narzędzie | Do czego |
| :--- | :--- |
| `import_status` | postęp wszystkich zadań |
| `import_next` | następne dostępne zadanie i otwarte punkty |
| `import_task` | treść zadania |
| `import_check` / `import_uncheck` | odhaczenie z dowodem / cofnięcie z powodem |
| `import_block` | ustawienie lub zdjęcie blokady |
| `import_add_item` | nowy punkt odkryty w trakcie |
| `import_verify` | build (ostrzeżenia = błędy), testy, checklista maszyn, strażnik ROM-ów |
| `import_drift` | różnice wspólnego kodu względem `wpf-app` |

Zachowanie emulatorów sprawdza osobny MCP aplikacji `wpfapp4-runtime` (aplikacja musi działać).

Ścieżkę źródła można zmienić zmienną `WPF_APP_SOURCE`.

### Cykl pracy

`import_next` → gałąź `import/Tnn-...` → `import_drift` → rdzeń → `import_verify` → moduł i UI →
sprawdzenie przez `wpfapp4-runtime` → dokumentacja → `import_verify` → commit.

Testy serwera: `python -m unittest discover -s tools/import-mcp`.

Liczby linii i stan źródła w plikach zadań pochodzą z odczytu z 2026-11-28; informacje o statusach
w `wpf-app` pochodzą z jego dokumentacji i nie były weryfikowane uruchomieniem.
