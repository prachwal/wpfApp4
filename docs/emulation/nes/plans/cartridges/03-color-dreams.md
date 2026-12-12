# Color Dreams (mapper 11) — plan implementacji

**Cel:** prosty układ z jednym rejestrem. Zasady wspólne: [00-common.md](00-common.md).

**Stan:** wykonany 2026-12-12. Aktualizacja: 2026-12-12. ROM-y lokalne: 6.

## Zachowanie (nesdev „Color Dreams”)

- Zapis `$8000-$FFFF`, układ `CCCC LLPP`: bity 0-1 bank PRG 32 KiB, bity 4-7 bank CHR 8 KiB; bity 2-3 (obejście blokady) bez skutku.
- Lustro stałe z nagłówka.
- Konflikty magistrali: tak (wartość AND bajt ROM-u pod adresem zapisu).

## Zadanie 1

**Pliki:** utwórz `Mappers/ColorDreams.cs`, `ColorDreamsMapperTests.cs`; zmień `NesMapperFactory.cs`.

- [ ] Testy: `Low_Bits_Select_32K_Prg_High_Nibble_Selects_Chr`, `Bus_Conflict_Ands_With_Rom_Byte`, `Bank_Numbers_Wrap`, `State_Round_Trips`.
- [ ] Implementacja i `case 11` (PRG wielokrotność 32 KiB, CHR wielokrotność 8 KiB).

## Zadanie 2: ROM-y

`other/fceuxd.nes`, `other/nestopia.nes`, `other/nintendulator.nes`, `other/test001.nes` (po 64 KiB PRG i CHR). Nie zgłaszają wyniku, a ich treści i oczekiwanego obrazu nie znam.

- [ ] `holy-mapperel/testroms/M11_P64K_C64K_V.nes` i `M11_P64K_CR32K_V.nes` pokazują kod `0000`. To właściwy werdykt tego planu.
- [ ] Obejrzyj każdy przez MCP i porównaj z emulatorem referencyjnym; różnice opisz.
- [ ] Po akceptacji dodaj sumy klatek do `MapperRomTests.cs`.

## Zamknięcie

Lista z [00-common.md](00-common.md#zamknięcie-każdego-planu).
