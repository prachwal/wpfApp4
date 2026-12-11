# Game Boy DMG — magistrala i mapa pamięci

## Cel i zakres

Projekt mapy adresowej DMG, routingu dostępu CPU/PPU/DMA i arbitrażu. To źródło prawdy dla tego, kto widzi dany adres w danej fazie; urządzenia nie implementują własnych kopii mapy.

## Stan

częściowo zaimplementowany w `GameBoyBus`: mapa DMG, echo RAM, IO, taktowanie urządzeń, DMA i snapshot. Odczyty debuggerowe korzystają z tej samej magistrali, a implementacja PPU nie modeluje pełnego arbitrażu faz. Testy maszyny: `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests`; benchmark Release: 1 mln `JP` z taktowaniem urządzeń, best-of-3 117,8 ms.

## Projekt

- Mapa DMG: kartridż `0000–7FFF`, VRAM `8000–9FFF`, cartridge RAM `A000–BFFF`, WRAM `C000–DFFF`, echo `E000–FDFF`, OAM `FE00–FE9F`, obszar niedostępny `FEA0–FEFF`, IO `FF00–FF7F`, HRAM `FF80–FFFE`, IE `FFFF`.
- Odczyt/zapis kierować do cartridge, PPU, RAM, urządzeń IO lub kontrolera przerwań; echo RAM aliasuje właściwe WRAM. Zachowanie nieużywanych adresów jest jawne i testowane, bez arbitralnego `0xFF` w każdym przypadku.
- Dostęp zawiera inicjatora (CPU/PPU/DMA/debugger), typ i fazę cyklu, by stosować blokady i side effects. Debugger ma jawnie ustaloną semantykę: podgląd bez efektów ubocznych albo odczyt magistrali.
- Nie wprowadzać `double` ani zegarów niezależnych per urządzenie. `RunTo`/tick urządzeń i kolejność zdarzeń mają być deterministyczne przy tym samym wejściu.
- Snapshot obejmuje RAM i stan routingu/arbitra, ale nie duplikuje snapshotów urządzeń, które posiadają własne rejestry.

## Integracja i testy

Testy granic każdego zakresu, echo RAM, aliasów IO, side effects rejestrów, blokad PPU/DMA, debugger peek i deterministycznego porządku zdarzeń. Zewnętrzne urządzenia korzystają z kontraktów magistrali w Emu.Abstractions; dodawać kontrakt tylko jeśli istniejące nie wystarczą.

## Źródła i powiązania

- [Pan Docs: memory map](https://gbdev.io/pandocs/Memory_Map.html)
- [Pan Docs: bus conflicts](https://gbdev.io/pandocs/Accessing_VRAM_and_OAM.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
