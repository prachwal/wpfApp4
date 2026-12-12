# Nietypowe obrazy (NROM-368, AxROM 16 KiB, zły nagłówek) — plan

**Cel:** trzy pliki z `roms/nes`, których mappery są znane, a mimo to się nie ładują. Zasady wspólne: [00-common.md](00-common.md).

**Stan:** wykonany 2026-12-12. Aktualizacja: 2026-12-12.

| Plik | Dziś | Decyzja |
|---|---|---|
| `nrom368/test1.nes` | mapper 0, PRG 48 KiB odrzucone | obsłużyć (zadanie 1) |
| `other/oam3.nes` | mapper 7, PRG 16 KiB odrzucone | obsłużyć (zadanie 2) |
| `other/LINUSMUS.NES` | magia `NES\x1B` zamiast `NES\x1A` | bez zmian: plik uszkodzony, odrzucenie jest poprawne |

## Zadanie 1: NROM-368

48 KiB PRG: adres `$4800-$FFFF` czyta bajt `adres − $4000` (pierwsze 2 KiB obrazu są niewidoczne). Źródło: `nrom368/nes.cfg` i nesdev „NROM”.

**Pliki:** `NesMapperFactory.cs` (klasa `NromMapper` i warunek rozmiaru), `MapperTests.cs`, `MapperRomTests.cs`.

- [ ] Test `Nrom368_Maps_4800_To_Ffff`: `$4800` = bajt `$0800`, `$FFFF` = bajt `$BFFF`, `$4020-$47FF` otwarta magistrala.
- [ ] Test ROM: nametable zawiera „HELLO, WORLD!” zakodowane jako `znak − $20` (patrz `nrom368/test1.c`).
- [ ] Sprawdź, że rejestry `$4000-$401F` nadal obsługuje magistrala, nie kartridż.

## Zadanie 2: AxROM z 16 KiB

**Pliki:** `NesMapperFactory.cs`, `Mappers/Axrom.cs`, `MapperTests.cs`.

- [ ] Test `Axrom_16K_Is_Mirrored`: `$8000` i `$C000` czytają ten sam bajt.
- [ ] `other/oam3.nes`: odbiór przez MCP, potem suma klatki.

## Zamknięcie

Lista z [00-common.md](00-common.md#zamknięcie-każdego-planu).
