# Mega Drive i konsola 68000 (opcjonalne)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opisy: [megadrive.md](../../megadrive.md),
[console68000.md](../../console68000.md).

## G1. Wierniejszy YM2612

`Ym2612.cs` jest przybliżeniem. **[ZE ŹRÓDŁA]** algorytmy operatorów, obwiednie, detune, LFO, flaga busy, DAC.

- [ ] Testy: każdy z 8 algorytmów, czas ataku i wybrzmiewania, busy po zapisie. Pomiar kosztu na klatkę przed i po.

## G2. Czas VDP i Z80

FIFO, budżet slotów DMA, zatrzymanie 68000 podczas DMA, impuls przerwania Z80. **Wymaga zgody użytkownika** (gorąca
pętla, ryzyko regresji).

## G3. Mapery i SRAM

Zapis SRAM kartridża do pliku `.srm` obok ROM-u (z ochroną `MediaFileVersion`) i najpopularniejszy maper SSF2.

- [x] Testy: SRAM przeżywa wyłączenie (wysunięcie, ponowne włożenie, restart maszyny, zamknięcie) i trafia do `.srm` obok ROM-u; plik zmieniony z zewnątrz lub o złym rozmiarze nie jest nadpisywany (kopia `.conflict-*`); drugi egzemplarz nie dostaje tego samego `.srm` (MediaLocks).
- [x] Testy: ROM większy niż 4 MiB przełącza banki rejestrami `$A130F3`-`$A130FF`, okno Z80 widzi te same strony, migawka bez pola stron wczytuje się. Pomiar `ReleaseClockBenchmark`: przed 2,10/2,55/2,20 ms, po 2,15/2,09/2,12 ms (25 000 cykli, szum); ścieżka odczytu bez zmian.
- [ ] Otwarte: SRAM z nagłówka o nieparzystym starcie (`$200001`, tylko bajty nieparzyste, np. Sonic 3) nie jest rozpoznawany; maper SSF2 sprawdzony tylko na obrazach syntetycznych; funkcja nie ma jeszcze obserwacji przez MCP (ścieżka `.srm` jest w `MediaInUse`, slot `sram`).

## C1. Przerwanie wejścia w konsoli 68000

Stan 2026-12-09: zrobione wcześniej (commit 2e2a0cc), plan był nieaktualny. `Console68000Bus.UpdateInterrupt` ustawia poziom 1,
gdy bit 0 `$FF0006` jest ustawiony i bufor wejścia nie jest pusty.

- [x] Test: znak w buforze przy ustawionej masce daje poziom 1; odczyt znaku go opuszcza
  (`ControlRegisterIrqEnabledAssertsAndClearsLevelOneInterrupt`, w tym brak przerwania przy wyłączonej masce).
