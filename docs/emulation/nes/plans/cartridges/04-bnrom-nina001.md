# BNROM i NINA-001 (mapper 34) — plan implementacji

**Cel:** dwie płytki pod jednym numerem. Zasady wspólne: [00-common.md](00-common.md).

**Stan:** wykonany 2026-12-12. Aktualizacja: 2026-12-12. ROM-y lokalne: 3 (tylko BNROM).

## Zachowanie (nesdev „INES Mapper 034”)

- **BNROM:** zapis `$8000-$FFFF` wybiera bank PRG 32 KiB, z konfliktami magistrali; CHR-RAM 8 KiB; lustro z nagłówka.
- **NINA-001:** `$7FFD` bank PRG 32 KiB (bit 0), `$7FFE` bank CHR 4 KiB pod `$0000`, `$7FFF` bank CHR 4 KiB pod `$1000`; PRG-RAM `$6000-$7FFF` (rejestry to te same adresy, zapis trafia też do RAM).
- Wybór: submapper 1 = NINA-001, 2 = BNROM; bez submappera CHR-ROM większy niż 8 KiB = NINA-001, inaczej BNROM.

## Zadanie 1

**Pliki:** utwórz `Mappers/Mapper34.cs` (dwie klasy), `Mapper34Tests.cs`; zmień `NesMapperFactory.cs`.

- [ ] Testy: `Bnrom_Switches_32K`, `Bnrom_Bus_Conflict`, `Nina_Registers_At_7FFD_7FFF`, `Nina_Registers_Also_Write_PrgRam`, `Board_Choice_By_Submapper_And_Chr_Size`, `State_Round_Trips`.
- [ ] Implementacja i `case 34`.

## Zadanie 2: ROM

`240pee/240pee-bnrom.nes` (zestaw testów obrazu 240p, BNROM).

- [ ] Przez MCP: menu się pokazuje, co najmniej trzy ekrany z menu wyglądają poprawnie (przejście między nimi przełącza banki).
- [ ] Suma klatki ekranu menu w `MapperRomTests.cs`.
- [ ] `holy-mapperel/testroms/M34_P128K_H.nes` i `M34_P128K_CR8K_H.nes` pokazują kod `0000` (przy nagłówku bez NES 2.0 wybór płytki musi iść po rozmiarze CHR, inaczej test się zawiesza).
- NINA-001: brak lokalnego ROM-u; werdykt z testów jednostkowych.

## Zamknięcie

Lista z [00-common.md](00-common.md#zamknięcie-każdego-planu).
