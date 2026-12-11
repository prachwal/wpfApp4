# Plan: Nintendo Game Boy

## Cel i zakres

Plan dodania emulacji przenośnej konsoli Nintendo Game Boy do WpfApp4. Pierwszym celem jest monochromatyczny Game Boy (DMG), wierny sprzętowi i testowany bez ROM-ów dołączonych do repozytorium. Game Boy Color (CGB) jest osobnym etapem rozszerzenia; kompatybilność wsteczna CGB nie oznacza, że funkcje CGB są częścią etapu DMG.

Zakres obejmuje rdzeń CPU Sharp LR35902, magistralę i pamięć, PPU/LCD, timer, przerwania, APU, wejście joypada, port szeregowy/link, kartridże z kontrolerami banków, zapis baterii, moduł WPF, MCP, debugger, save states, testy i dokumentację. Nie obejmuje Game Boy Advance, Super Game Boy, emulacji akcesoriów niezwiązanych z podstawową maszyną ani ROM-ów w repozytorium.

## Stan

DMG baseline zaimplementowany. Aktualizacja: 2026-12-11. Projekty CPU, urządzeń, maszyny i modułu WPF mają testy; runtime MCP smoke test potwierdził ładowanie modułu, dodawanie maszyny, ROM, start i odczyt debuggera. Każdy blok ma osobny projekt w katalogu [`game-boy/`](game-boy/cpu.md) i jest podlinkowany w tabeli poniżej. Dokładność CPU/PPU pozostaje częściowa, a CGB poza zakresem.

## Decyzje i założenia

- Pierwszym profilem jest DMG; warianty sprzętu i różnice rewizji dodaje się tylko po określeniu kryterium zgodności i testu.
- CPU LR35902 otrzymuje własny projekt. Nie zakłada się zgodności instrukcji ani cykli z istniejącymi Z80/8080, mimo podobieństwa zestawu instrukcji.
- Czas emulacji jest oparty o całkowitą liczbę taktów zegara Game Boya. CPU, PPU, timer, APU i DMA muszą współdzielić jedną oś czasu; instrukcja CPU nie może zastępować dokładnego harmonogramu dostępu do magistrali.
- ROM-y BIOS/boot i ROM-y testowe są lokalnymi zasobami użytkownika/testera i nie trafiają do repozytorium. Testy zewnętrzne pomijają się z czytelnym powodem, gdy plików brakuje.
- Nazwy projektów produkcyjnych powinny odpowiadać rzeczywistym granicom: `WpfApp4.Emu.Cpu.Lr35902`, `WpfApp4.Emu.Devices.GameBoy`, `WpfApp4.Emu.Machines.GameBoy`, `WpfApp4.Modules.GameBoy`; ostateczny podział urządzeń zatwierdzić przy etapie 1 po sprawdzeniu katalogu projektów i indeksu.

## Architektura docelowa

Zależności prowadzą w dół zgodnie z [mapą architektury](../../architecture.md): moduł UI korzysta z kontraktów aplikacji, maszyna łączy CPU, pamięć i urządzenia, a projekty emulacji nie zależą od WPF.

| Obszar | Odpowiedzialność |
|---|---|
| CPU LR35902 | Rejestry, instrukcje, flagi, cykle maszynowe, HALT/STOP, przerwania i dostęp debuggera. |
| Urządzenia Game Boy | PPU/LCD, APU, timer, joypad, serial/link, DMA i kontrolery kartridża. |
| Maszyna Game Boy | Mapa pamięci DMG, magistrala, zegar, profile, reset, ładowanie kartridża, stan zapisu i koordynacja urządzeń. |
| Moduł Game Boy | Sesja i ViewModel, widok, lokalizacja PL/EN, kontrolery i rejestracja w aplikacji/MCP. |
| Testy | Projekty 1:1 dla CPU, urządzeń, maszyny i modułu zgodnie ze strukturą `tests/`. |

Nie należy umieszczać wszystkich mapperów kartridża w CPU ani logiki sprzętowej w module UI. Współdzielone abstractions wprowadzać dopiero wtedy, gdy istnieje drugi rzeczywisty przypadek użycia.

## Projekty poszczególnych bloków DMG

Każdy blok ma osobny dokument projektowy. Ten plan określa kolejność i zakres całej maszyny; szczegóły odpowiedzialności, stanu, synchronizacji i testów są utrzymywane wyłącznie w dokumentach poniżej.

| Blok | Projekt |
|---|---|
| CPU Sharp LR35902 | [cpu.md](game-boy/cpu.md) |
| PPU i LCD | [ppu-lcd.md](game-boy/ppu-lcd.md) |
| Timer i dzielnik | [timer.md](game-boy/timer.md) |
| Kontroler przerwań | [interrupt-controller.md](game-boy/interrupt-controller.md) |
| APU | [apu.md](game-boy/apu.md) |
| OAM DMA | [oam-dma.md](game-boy/oam-dma.md) |
| Joypad | [joypad.md](game-boy/joypad.md) |
| Port szeregowy | [serial.md](game-boy/serial.md) |
| Magistrala i mapa pamięci | [bus-memory.md](game-boy/bus-memory.md) |
| Kartridż i kontrolery banków | [cartridge-mbc.md](game-boy/cartridge-mbc.md) |

Każdy dokument opisuje DMG. Rozszerzenia właściwe dla CGB są odkładane do etapu 7 i nie mogą po cichu rozszerzać kryteriów ukończenia DMG.

## Etapy i kryteria ukończenia

Każdy etap ma zakończyć się działającym kodem, testami, aktualizacją indeksów dokumentacji oraz weryfikacją bezpośrednio w aplikacji przez runtime MCP.

1. **Rozpoznanie i kontrakty — wykonane częściowo.** Projekty są zgodne z granicami repozytorium i mają osobne testy. Do sprawdzenia pozostały końcowe kontrakty app/MCP i pełna walidacja dokumentacji.
2. **CPU LR35902 — częściowo zaimplementowany.** Legalne opcode'y bazowe i CB, debugger, snapshot, przerwania, `EI` delay, HALT bug i STOP mają testy jednostkowe. Jest benchmark Release 5 mln `JP`, lecz brak wcześniejszej wersji do porównania przed/po. Magistrala jest taktowana na dostępie, lecz CPU nie odtwarza mikrooperacji rejestr po rejestrze. Brakuje zewnętrznych ROM-ów zgodności.
3. **DMG — urządzenia — częściowo zaimplementowane.** Istnieją mapa pamięci, timer, joypad, serial bez peera, DMA, PPU i APU z testami. PPU używa stałego bazowego czasu transferu i kary SCX, bez kar FIFO dla window/obiektów; zachowanie sprzętowe wymaga ROM-ów referencyjnych.
4. **Kartridże — częściowo zaimplementowane.** ROM-only i MBC1/2/3/5, RAM, MBC3 RTC, rumble, snapshot i API danych baterii mają testy syntetyczne. Zapis pliku baterii z ochroną `MediaLocks`/`MediaFileVersion` wymaga ukończenia w module.
5. **DMG jako aplikacja — zaimplementowane.** Moduł, profil, widok rastrowy 160×144, wejście, audio/WAV, save states, debugger, ładowanie kartridża i kontrolery MCP są podłączone. Smoke test runtime dodał tymczasową maszynę, wczytał syntetyczny ROM, uruchomił go, potwierdził wykonanie CPU i wysunął ROM.
6. **Dokumentacja i checklisty — zaimplementowane.** Powstał dokument maszyny i pliki projektowe bloków, zaktualizowano roadmapę, checklistę, indeks emulacji, architekturę i pokrycie MCP. `validate-docs.ps1` i `emulation-checklist.ps1 validate` przechodzą.
7. **CGB — osobny zakres.** Dopiero po ukończeniu DMG: tryb natywny CGB oraz kompatybilność DMG, podwójna szybkość, banki VRAM/WRAM, palety, HDMA, przerwania i różnice PPU/APU. Kryterium: profile CGB, testy dedykowanych zachowań i ROM-y zgodności CGB. Nie oznaczać CGB jako obsługiwanego wcześniej.

## Weryfikacja

- CPU: testy instrukcji i flag, cykli, przerwań, HALT/STOP i zestaw testów ROM zewnętrznych (np. Mooneye Test Suite, Blargg CPU instruction tests).
- PPU: testy mode 2/3/0/1, blokad VRAM/OAM, STAT, VBlank, window/sprites i timing; użyć testów ROM PPU (np. Mooneye i dmg-acid2) z licencją/źródłem zapisanym przy testach.
- Timer/APU/DMA: testy zachowania krawędzi i cykli; DMA sprawdza widoczność magistrali i konflikty dostępu CPU.
- Kartridże: sztuczne obrazy generowane w testach oraz zewnętrzne ROM-y; żadne ROM-y chronione prawem autorskim nie są kopiowane do repozytorium.
- Integracja: testy w runtime MCP; porównać obraz, stan, wejście i dźwięk. Zmiany hot path wymagają pomiaru według zasad w `AGENTS.md`.
- Po dodaniu maszyny zaktualizować checklistę i roadmapę oraz uruchomić `scripts/validate-docs.ps1`.

## Ryzyka i otwarte kwestie

- LR35902 ma własne zachowania cyklowe i nielegalne opkody; użycie Z80 jako gotowego CPU może dać pozorną zgodność przy błędach timingowych.
- Timing PPU, blokady magistrali, przerwania STAT i wyścigi timerów wymagają testów ROM oraz śledzenia faz; sama poprawność obrazu w kilku grach nie wystarczy.
- CGB i różnice rewizji mogą wymagać osobnego modelu zegara/PPU. Nie wprowadzać ich abstrakcji przed etapem CGB.
- RTC MBC3 i zapis baterii mają stan poza RAM-em maszyny; trzeba określić zachowanie przy szybkim zapisie, wysunięciu kartridża i zmianie pliku zewnętrznej.
- Ustalić podczas etapu 1, czy projekt CPU pozostaje `Cpu.Lr35902`, czy jest częścią `Devices.GameBoy`; decyzję uzasadnić odpowiedzialnością i konwencją indeksu, nie samym numerem producenta.

## Źródła techniczne

- [Pan Docs](https://gbdev.io/pandocs/) — żywa dokumentacja mapy pamięci, CPU, PPU, dźwięku, timerów, przerwań, CGB i kartridży.
- [Pan Docs — repozytorium i licencja](https://github.com/gbdev/pandocs) — źródło dokumentacji i zasady jej użycia.
- [Mooneye Test Suite](https://github.com/Gekkio/mooneye-test-suite) — testy zgodności sprzętowej; ROM-y utrzymywać poza repozytorium.
- [dmg-acid2](https://github.com/mattcurrie/dmg-acid2) — test zgodności obrazu DMG PPU; ROM utrzymywać poza repozytorium.
- [Blargg's test ROMs](https://github.com/retrio/gb-test-roms) — zestawy CPU i urządzeń; sprawdzić licencję i źródło przed użyciem.

## Powiązane materiały

- [Indeks planów emulacji](README.md)
- [Roadmapa maszyn](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [Indeks emulacji](../README.md)
- [Architektura](../../architecture.md)
