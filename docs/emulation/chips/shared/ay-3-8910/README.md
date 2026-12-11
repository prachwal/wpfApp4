# AY-3-8910 / YM2149

## Cel i zakres

Wspólny generator dźwięku używany przez CPC, MSX, ZX Spectrum, Atari ST i odtwarzacz AY.

## Stan

🟠 Kod i dema istnieją; pełna zgodność analogowa oraz różnice wszystkich odmian nie są potwierdzone.

## Implementacja i dowody

- Kod: [Ay38910.cs](../../../../../src/Emulation/WpfApp4.Emu.Devices.Ay/Ay38910.cs).
- Demo/test: [AyDemos.cs](../../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AyDemos.cs).
- Wspólny model obsługuje rodziny AY-3-8910 i YM2149; konfiguracje maszyn określają zegar i podłączenie portów.

## Ograniczenia

Nie należy utożsamiać wspólnego rdzenia z dokładnym modelem każdego klonu ani z analogową charakterystyką konkretnego układu. Szczegóły integracji maszyn są w [inwentarzu](../../inventory.md).

## Wybrane źródło porównawcze

- [MAME `ay8910.cpp`](https://github.com/mamedev/mame/blob/master/src/devices/sound/ay8910.cpp) — rozróżnia warianty AY/YM, obsługę portów i model wyjścia.

## Powiązane materiały

[Inwentarz](../../inventory.md), [checklista](../../checklist.md).
